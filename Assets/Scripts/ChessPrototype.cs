using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using Unity.XR.CoreUtils;

/// <summary>Playable local chess prototype. Board coordinates use x=file, z=rank.</summary>
public sealed class ChessPrototype : MonoBehaviour
{
    private sealed class Piece
    {
        public char kind;
        public bool white;
        public bool hasMoved;
        public GameObject visual;
        public Vector2Int square;
    }

    private readonly Piece[,] board = new Piece[8, 8];
    private readonly List<GameObject> highlights = new List<GameObject>();
    private readonly List<GameObject> pieceViews = new List<GameObject>();
    private readonly Dictionary<string, int> repetitionCounts = new Dictionary<string, int>();
    private readonly Dictionary<Renderer, MaterialPropertyBlock> captureTintOriginals = new Dictionary<Renderer, MaterialPropertyBlock>();
    private Piece selected;
    private bool whiteToMove = true;
    private bool gameOver;
    private bool gameStarted;
    private bool menuOpen = true;
    private bool joinPanelOpen;
    private bool manualIpEntry;
    private bool promotionPending;
    private bool remotePromotionPending;
    private Piece promotingPawn;
    private Vector2Int pendingPromotionFrom, pendingPromotionTo;
    private int halfmoveClock;
    private Vector2Int enPassantSquare = new Vector2Int(-1,-1);
    private bool pointerActive, draggingBoard;
    private Vector2 pointerStart, pointerLast;
    private string status = "Brancas começam";
    private string hostAddress = string.Empty;
    private string hostIp = string.Empty;
    private readonly List<string> discoveredHosts = new List<string>();
    private LanChessTransport lan;
    private bool lanMode, lanHost, lanConnected, localIsWhite = true;
    private bool pendingLanMove;
    private bool arMode, arBoardPlaced, arAdjustingBoard;
    private float arBoardScale=.07f;
    private const int LanPort = LanChessTransport.DefaultPort;
    private ARRaycastManager arRaycastManager;
    private ARAnchorManager arAnchorManager;
    private ARAnchor boardAnchor;
    private static readonly List<ARRaycastHit> ArHits = new List<ARRaycastHit>();
    private bool arPlacementHit;
    private Pose arPlacementPose;
    private int anchorRequestId;
    private Transform boardRoot;
    private Material lightMat, darkMat, whiteMat, blackMat, highlightMat, captureMat;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreatePrototype()
    {
        if (FindAnyObjectByType<ChessPrototype>() != null) return;
        var root = new GameObject("Xadrez AR - Protótipo local");
        root.AddComponent<ChessPrototype>();
    }

    private void Start()
    {
        MakeMaterials();
        arMode=SetupARCameraRig();
        if(!arMode) SetupCamera();
        BuildBoard();
        if(arMode)
        {
            boardRoot.localScale=Vector3.one*arBoardScale;
            boardRoot.gameObject.SetActive(false);
            status="Mova o celular para detectar uma mesa e toque na superfície";
        }
        SetupPieces();
        RegisterCurrentPosition();
    }

    private bool SetupARCameraRig()
    {
        if(Application.platform!=RuntimePlatform.Android) return false;

        var xrManager=XRGeneralSettings.Instance!=null?XRGeneralSettings.Instance.Manager:null;
        if(xrManager==null || xrManager.activeLoader==null)
        {
            Debug.LogWarning("ARCore não iniciou neste aparelho. Abrindo o tabuleiro no modo 3D sem RA.");
            return false;
        }

        var cam=Camera.main;
        if(cam==null)
        {
            var cameraObject=new GameObject("AR Camera");
            cameraObject.tag="MainCamera";
            cam=cameraObject.AddComponent<Camera>();
        }

        var sessionObject=new GameObject("AR Session");
        sessionObject.AddComponent<ARSession>();

        var originObject=new GameObject("XR Origin (AR)");
        var offsetObject=new GameObject("Camera Offset");
        offsetObject.transform.SetParent(originObject.transform,false);
        cam.transform.SetParent(offsetObject.transform,false);
        cam.transform.localPosition=Vector3.zero;
        cam.transform.localRotation=Quaternion.identity;
        var origin=originObject.AddComponent<XROrigin>();
        origin.Camera=cam;
        origin.CameraFloorOffsetObject=offsetObject;
        origin.RequestedTrackingOriginMode=XROrigin.TrackingOriginMode.Device;
        origin.CameraYOffset=0f;

        var planes=originObject.AddComponent<ARPlaneManager>();
        planes.requestedDetectionMode=PlaneDetectionMode.Horizontal;
        originObject.AddComponent<ARInputManager>();
        arRaycastManager=originObject.AddComponent<ARRaycastManager>();
        arAnchorManager=originObject.AddComponent<ARAnchorManager>();

        cam.clearFlags=CameraClearFlags.Color;
        cam.backgroundColor=Color.black;
        cam.fieldOfView=60f;
        if(cam.GetComponent<ARCameraManager>()==null) cam.gameObject.AddComponent<ARCameraManager>();
        if(cam.GetComponent<ARCameraBackground>()==null) cam.gameObject.AddComponent<ARCameraBackground>();

        var poseDriver=cam.GetComponent<TrackedPoseDriver>();
        if(poseDriver==null) poseDriver=cam.gameObject.AddComponent<TrackedPoseDriver>();
        // A driver is created on an active camera. Suspend it while replacing its default actions,
        // then re-enable it so Input System binds the ARCore handheld pose actions reliably.
        poseDriver.enabled=false;
        poseDriver.trackingType=TrackedPoseDriver.TrackingType.RotationAndPosition;
        poseDriver.updateType=TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        var positionAction=new InputAction("AR Camera Position",InputActionType.Value,"<XRHMD>/centerEyePosition",expectedControlType:"Vector3");
        positionAction.AddBinding("<HandheldARInputDevice>/devicePosition");
        var rotationAction=new InputAction("AR Camera Rotation",InputActionType.Value,"<XRHMD>/centerEyeRotation",expectedControlType:"Quaternion");
        rotationAction.AddBinding("<HandheldARInputDevice>/deviceRotation");
        poseDriver.positionInput=new InputActionProperty(positionAction);
        poseDriver.rotationInput=new InputActionProperty(rotationAction);
        poseDriver.ignoreTrackingState=false;
        poseDriver.enabled=true;

        return true;
    }

    private void MakeMaterials()
    {
        lightMat = Mat(new Color(.82f,.75f,.62f)); darkMat = Mat(new Color(.22f,.29f,.31f));
        whiteMat = Mat(new Color(.94f,.91f,.82f)); blackMat = Mat(new Color(.12f,.14f,.17f));
        highlightMat = Mat(new Color(.2f,.85f,.42f,.7f));
        captureMat = Mat(new Color(1f,.16f,.12f,.9f));
    }

    private Material Mat(Color color)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        var m = new Material(shader); m.color = color; return m;
    }

    private void SetupCamera()
    {
        var cam = Camera.main;
        if (cam == null) { var go = new GameObject("Main Camera"); go.tag = "MainCamera"; cam = go.AddComponent<Camera>(); }
        cam.transform.position = new Vector3(0, 8.7f, -7.6f);
        cam.transform.rotation = Quaternion.Euler(48f, 0f, 0f);
        cam.fieldOfView = 48f; cam.backgroundColor = new Color(.12f,.17f,.2f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        if (FindAnyObjectByType<Light>() == null)
        {
            var light = new GameObject("Luz").AddComponent<Light>(); light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(48f,-25f,0f); light.intensity = 1.2f;
        }
    }

    private void BuildBoard()
    {
        boardRoot = new GameObject("Tabuleiro (origem AR)").transform;
        for (int z=0; z<8; z++) for(int x=0; x<8; x++)
        {
            var tile = GameObject.CreatePrimitive(PrimitiveType.Cube); tile.name = $"Casa {File(x)}{z+1}";
            tile.transform.SetParent(boardRoot,false); tile.transform.localPosition = new Vector3(x-3.5f,-.08f,z-3.5f);
            tile.transform.localScale = new Vector3(.99f,.16f,.99f); tile.GetComponent<Renderer>().sharedMaterial = ((x+z)%2==0)?lightMat:darkMat;
        }
        var baseObj = GameObject.CreatePrimitive(PrimitiveType.Cube); baseObj.name="Base do tabuleiro"; baseObj.transform.SetParent(boardRoot,false);
        baseObj.transform.localPosition=new Vector3(0,-.2f,0); baseObj.transform.localScale=new Vector3(8.2f,.12f,8.2f);
        baseObj.GetComponent<Renderer>().sharedMaterial=Mat(new Color(.16f,.12f,.09f));
    }

    private void SetupPieces()
    {
        const string back="RNBQKBNR";
        for(int x=0;x<8;x++) { Add(back[x],true,x,0); Add('P',true,x,1); Add('P',false,x,6); Add(back[x],false,x,7); }
    }

    private void Add(char kind,bool white,int x,int z)
    {
        var piece=new Piece { kind=kind, white=white, square=new Vector2Int(x,z) };
        var group=new GameObject((white?"Branca ":"Preta ")+kind); group.transform.SetParent(boardRoot,false);
        group.transform.localPosition=Pos(x,z); piece.visual=group;
        CreatePieceModel(group,kind,white);
        // Keep selection reliable even if a model's MeshCollider is hard to tap.
        var hitbox=group.AddComponent<CapsuleCollider>();
        hitbox.center=new Vector3(0,.48f,0); hitbox.height=1.05f; hitbox.radius=.38f;
        board[x,z]=piece;
        pieceViews.Add(group);
    }

    private string PieceName(char kind)
    {
        switch(kind) { case 'P':return "Pawn"; case 'R':return "Rook"; case 'N':return "Knight"; case 'B':return "Bishop"; case 'Q':return "Queen"; default:return "King"; }
    }

    private void CreatePieceModel(GameObject group,char kind,bool white)
    {
        string prefabName=(white?"White ":"Black ")+PieceName(kind);
        var prefab=Resources.Load<GameObject>("ChessPieces/"+prefabName);
        if(prefab==null) { Debug.LogError($"Modelo de peça não encontrado: Resources/ChessPieces/{prefabName}.prefab"); return; }
        var model=Instantiate(prefab,group.transform);
        model.name=prefabName; model.transform.localPosition=Vector3.zero;
        model.transform.localRotation=Quaternion.identity; model.transform.localScale=Vector3.one*.78f;
        FixModelMaterials(model);
    }

    private void PromotePiece(Piece pawn,char promotedKind)
    {
        pawn.kind=promotedKind; pawn.visual.name=(pawn.white?"Branca ":"Preta ")+promotedKind;
        foreach(Transform child in pawn.visual.transform) DestroySceneObject(child.gameObject);
        CreatePieceModel(pawn.visual,promotedKind,pawn.white);
    }

    private void DestroySceneObject(UnityEngine.Object target)
    {
        if(target==null) return;
        if(Application.isPlaying) Destroy(target);
        else DestroyImmediate(target);
    }

    private void FixModelMaterials(GameObject model)
    {
        var urpShader=Shader.Find("Universal Render Pipeline/Lit");
        if(urpShader==null) return;
        foreach(var renderer in model.GetComponentsInChildren<Renderer>())
        {
            var materials=renderer.materials;
            for(int i=0;i<materials.Length;i++)
            {
                var material=materials[i];
                var texture=material.HasProperty("_BaseMap")?material.GetTexture("_BaseMap"):material.GetTexture("_MainTex");
                var tint=material.HasProperty("_BaseColor")?material.GetColor("_BaseColor"):material.GetColor("_Color");
                material.shader=urpShader;
                if(texture!=null) material.SetTexture("_BaseMap",texture);
                material.SetColor("_BaseColor",tint);
            }
            renderer.materials=materials;
        }
    }

    private Vector3 Pos(int x,int z)=>new Vector3(x-3.5f,.02f,z-3.5f);
    private char File(int x)=>(char)('a'+x);

    private void Update()
    {
        PumpLanMessages();
        if(arMode && gameStarted && !menuOpen && !joinPanelOpen && (!arBoardPlaced||arAdjustingBoard) && arRaycastManager!=null)
        {
            arPlacementHit=arRaycastManager.Raycast(new Vector2(Screen.width*.5f,Screen.height*.5f),ArHits,TrackableType.PlaneWithinPolygon|TrackableType.PlaneWithinBounds);
            if(arPlacementHit) arPlacementPose=ArHits[0].pose;
        }
        if(!gameStarted||menuOpen||joinPanelOpen||promotionPending||gameOver) { pointerActive=false; draggingBoard=false; return; }
        if(!TryGetPointer(out var screenPosition,out var pressed,out var held,out var released)) return;
        if(pressed)
        {
            pointerActive=true; draggingBoard=false; pointerStart=screenPosition; pointerLast=screenPosition;
        }
        if(pointerActive && held)
        {
            if(!draggingBoard && (screenPosition-pointerStart).sqrMagnitude>144f) draggingBoard=true;
            if(draggingBoard)
            {
                float delta=screenPosition.x-pointerLast.x;
                boardRoot.Rotate(Vector3.up,delta*.45f,Space.World);
            }
            pointerLast=screenPosition;
        }
        if(!released || !pointerActive) return;
        bool wasDrag=draggingBoard;
        pointerActive=false; draggingBoard=false;
        if(wasDrag||IsPointerOverHud(screenPosition)) return;
        if(arMode&&(!arBoardPlaced||arAdjustingBoard)) { TryPlaceBoardOnPlane(screenPosition); return; }
        HandleTap(screenPosition);
    }

    private void TryPlaceBoardOnPlane(Vector2 screenPosition)
    {
        bool found=arRaycastManager!=null&&arRaycastManager.Raycast(screenPosition,ArHits,TrackableType.PlaneWithinPolygon|TrackableType.PlaneWithinBounds);
        if(!found && arPlacementHit)
        {
            found=true;
            var pose=arPlacementPose;
            ArHits.Clear();
            // The center reticle already holds a valid detected plane pose.
            PlaceBoardAtPose(pose);
            return;
        }
        if(!found)
        {
            status="Plano não localizado · mova o celular lentamente e tente novamente";
            return;
        }
        PlaceBoardAtPose(ArHits[0].pose);
    }

    private void PlaceBoardAtPose(Pose pose)
    {
        Vector3 up=pose.up;
        Vector3 forward=Vector3.ProjectOnPlane(Camera.main.transform.forward,up);
        if(forward.sqrMagnitude<.001f) forward=Vector3.ProjectOnPlane(Camera.main.transform.right,up);
        // The board mesh extends below its local origin; lift its origin so the base rests on the detected table.
        boardRoot.SetPositionAndRotation(pose.position+up*.02f,Quaternion.LookRotation(forward.normalized,up));
        boardRoot.gameObject.SetActive(true);
        arBoardPlaced=true;
        arAdjustingBoard=true;
        status="Ajuste posição e tamanho · confirme para travar";
    }

    private async void AttachBoardToAnchor(Pose pose,int requestId)
    {
        if(arAnchorManager==null) return;

        try
        {
            var result=await arAnchorManager.TryAddAnchorAsync(pose);
            if(requestId!=anchorRequestId)
            {
                if(result.value!=null) DestroySceneObject(result.value.gameObject);
                return;
            }
            if(result.status.IsSuccess() && result.value!=null)
            {
                boardRoot.SetParent(result.value.transform,true);
                var previousAnchor=boardAnchor;
                boardAnchor=result.value;
                if(previousAnchor!=null) Destroy(previousAnchor.gameObject);
                Debug.Log("Tabuleiro preso à âncora espacial ARCore.");
            }
            else Debug.LogWarning($"ARCore não criou âncora para o tabuleiro: {result.status}");
        }
        catch(Exception exception)
        {
            Debug.LogWarning($"Falha ao criar âncora AR para o tabuleiro: {exception.Message}");
        }
    }

    private void BeginBoardPlacement()
    {
        ClearSelection();
        anchorRequestId++;
        arAdjustingBoard=false;
        arBoardPlaced=false;
        if(boardRoot!=null) boardRoot.gameObject.SetActive(false);
        status="Aponte para a mesa e toque no retículo quando ele ficar verde";
    }

    private void PumpLanMessages()
    {
        while(lan!=null && lan.TryReceiveDiscoveredHost(out string address))
        {
            if(!discoveredHosts.Contains(address)) discoveredHosts.Add(address);
            status=discoveredHosts.Count==1?"1 sala encontrada":discoveredHosts.Count+" salas encontradas";
        }
        if(lan!=null && lan.DiscoveryCompleted && discoveredHosts.Count==0 && status.StartsWith("Procurando salas"))
            status="Nenhuma sala encontrada · tente novamente ou digite o IP";
        if(lan==null) return;
        while(lan.TryReceive(out var message))
        {
            switch(message.type)
            {
                case "peerConnected": status="Jogador conectado · aguardando início"; break;
                case "connected": status="Conectado ao anfitrião · sincronizando"; break;
                case "hello":
                    if(lanHost && !lanConnected)
                    {
                        lanConnected=true;
                        lan.Send(new ChessLanMessage { type="welcome" });
                        status="Adversário conectado · Brancas jogam";
                    }
                    break;
                case "welcome":
                    if(!lanHost)
                    {
                        lanMode=true; lanConnected=true; localIsWhite=false;
                        RestartGame(false); status="Conectado · Brancas jogam";
                    }
                    break;
                case "move":
                    ApplyNetworkMove(message);
                    break;
                case "requestMove":
                    if(lanHost) ApplyRemoteRequest(message);
                    break;
                case "reset":
                    if(!lanHost) { RestartGame(false); status="Partida reiniciada pelo anfitrião"; }
                    break;
                case "resign":
                    if(lanHost) { gameOver=true; status="Pretas desistiram · Brancas vencem"; ClearSelection(); SendGameOver(status); }
                    break;
                case "claimDraw":
                    if(lanHost && CanClaimDraw()) { ClaimDraw(); SendGameOver(status); }
                    break;
                case "gameOver": gameOver=true; status=message.text; ClearSelection(); break;
                case "error": pendingLanMove=false; promotionPending=false; remotePromotionPending=false; status="Falha LAN: "+message.text; break;
                case "disconnected": lanConnected=false; status="Conexão LAN encerrada"; break;
            }
        }
    }

    private void ApplyRemoteRequest(ChessLanMessage message)
    {
        if(!lanConnected || gameOver || whiteToMove || message.white) { RejectRemoteMove("Não é a vez das Pretas"); return; }
        if(message.fromX<0||message.fromX>7||message.fromZ<0||message.fromZ>7||message.toX<0||message.toX>7||message.toZ<0||message.toZ>7) { RejectRemoteMove("Coordenadas inválidas"); return; }
        var piece=board[message.fromX,message.fromZ];
        if(piece==null||piece.white||piece.kind=='P'&&(message.toZ==0||message.toZ==7)&&!IsPromotionChoice(ParsePromotion(message.promotion))) { RejectRemoteMove("Lance ou promoção inválidos"); return; }
        if(!CommitMove(piece,message.toX,message.toZ,ParsePromotion(message.promotion),true))
            RejectRemoteMove("Lance inválido rejeitado pelo anfitrião");
    }

    private void RejectRemoteMove(string reason) { try { lan?.Send(new ChessLanMessage { type="error", text=reason }); } catch { } }

    private void ApplyNetworkMove(ChessLanMessage message)
    {
        if(message.fromX<0||message.fromX>7||message.fromZ<0||message.fromZ>7||message.toX<0||message.toX>7||message.toZ<0||message.toZ>7) return;
        var piece=board[message.fromX,message.fromZ];
        if(piece==null) { status="Sincronização de lance inválida"; return; }
        pendingLanMove=false;
        if(!CommitMove(piece,message.toX,message.toZ,ParsePromotion(message.promotion),false)) status="Lance recebido inválido · reinicie a sala";
    }

    private char ParsePromotion(string value)=>string.IsNullOrEmpty(value)?'\0':char.ToUpperInvariant(value[0]);
    private bool SendMoveRequest(int fx,int fz,int tx,int tz,char promotion)
    {
        try { if(lan==null) throw new IOException("Conexão LAN indisponível"); lan.Send(new ChessLanMessage { type="requestMove", fromX=fx, fromZ=fz, toX=tx, toZ=tz, promotion=promotion=='\0'?"":promotion.ToString(), white=false }); return true; }
        catch(Exception e) { status="Falha ao enviar lance: "+e.Message; return false; }
    }
    private void SendMoveBroadcast(int fx,int fz,int tx,int tz,char promotion)
    {
        try { lan?.Send(new ChessLanMessage { type="move", fromX=fx, fromZ=fz, toX=tx, toZ=tz, promotion=promotion=='\0'?"":promotion.ToString(), white=true }); }
        catch(Exception e) { status="Falha ao sincronizar lance: "+e.Message; }
    }
    private void SendGameOver(string message)
    {
        try { lan?.Send(new ChessLanMessage { type="gameOver", text=message }); } catch { }
    }

    private void StartLanHost()
    {
        StopLan();
        lan=new LanChessTransport();
        try
        {
            lan.StartHost(); lanMode=true; lanHost=true; lanConnected=false; localIsWhite=true;
            hostIp=LanChessTransport.GetLocalIPv4();
            RestartGame(false);
            status=string.IsNullOrEmpty(hostIp)?"Sala criada · descubra o IP deste aparelho":"Aguardando jogador em "+hostIp+":"+LanPort;
        }
        catch(Exception e) { StopLan(); status="Não foi possível abrir a sala LAN: "+e.Message; menuOpen=true; }
    }

    private void StartLanClient()
    {
        string address=hostAddress.Trim();
        StopLan(); lan=new LanChessTransport(); lanMode=true; lanHost=false; lanConnected=false; localIsWhite=false;
        try { lan.Connect(address,LanPort); menuOpen=false; gameStarted=false; status="Conectando a "+address+":"+LanPort; }
        catch(Exception e) { status="Não foi possível conectar: "+e.Message; menuOpen=true; }
    }

    private void StartLanDiscovery()
    {
        StopLan();
        discoveredHosts.Clear();
        lan=new LanChessTransport();
        lan.StartDiscovery();
        status="Procurando salas no mesmo Wi-Fi…";
    }

    private void StopLan()
    {
        lan?.Dispose(); lan=null; lanMode=false; lanHost=false; lanConnected=false; localIsWhite=true; pendingLanMove=false;
    }

    private void OnDestroy()
    {
        lan?.Dispose();
    }

    private bool IsPointerOverHud(Vector2 screenPosition)
    {
        float guiY=Screen.height-screenPosition.y;
        return guiY<205f||guiY>Screen.height-82f;
    }

    private void HandleTap(Vector2 screenPosition)
    {
        var cam=Camera.main; if(cam==null) return;
        var ray=cam.ScreenPointToRay(screenPosition);
        if(!Physics.Raycast(ray,out var hit,100f)) return;
        var local=boardRoot.InverseTransformPoint(hit.point);
        int x=Mathf.FloorToInt(local.x+4f), z=Mathf.FloorToInt(local.z+4f);
        if(x<0||x>7||z<0||z>7) return;
        OnSquare(x,z);
    }

    private bool TryGetPointer(out Vector2 screenPosition,out bool pressed,out bool held,out bool released)
    {
        screenPosition=default; pressed=false; held=false; released=false;
        if(Touchscreen.current!=null)
        {
            var touch=Touchscreen.current.primaryTouch;
            pressed=touch.press.wasPressedThisFrame; held=touch.press.isPressed; released=touch.press.wasReleasedThisFrame;
            if(pressed||held||released) { screenPosition=touch.position.ReadValue(); return true; }
        }
        if(Mouse.current!=null)
        {
            pressed=Mouse.current.leftButton.wasPressedThisFrame; held=Mouse.current.leftButton.isPressed; released=Mouse.current.leftButton.wasReleasedThisFrame;
            if(pressed||held||released) { screenPosition=Mouse.current.position.ReadValue(); return true; }
        }
        return false;
    }

    private void OnSquare(int x,int z)
    {
        if(gameOver) return;
        if(pendingLanMove) { status="Aguardando validação do anfitrião"; return; }
        if(lanMode && !lanConnected) { status="Aguardando conexão com o adversário"; return; }
        if(lanMode && whiteToMove!=localIsWhite) { status="Aguardando a vez do adversário"; return; }
        var target=board[x,z];
        if(selected==null)
        {
            if(target!=null && target.white==whiteToMove && (!lanMode||target.white==localIsWhite))
            { selected=target; ShowMoves(selected); status=$"{(whiteToMove?"Brancas":"Pretas")}: {selected.kind} em {File(x)}{z+1}"; }
            return;
        }
        if(target==selected) { ClearSelection(); status=whiteToMove?"Brancas jogam":"Pretas jogam"; return; }
        if(target!=null && target.white==selected.white) { selected=target; ShowMoves(selected); return; }
        if(IsLegal(selected,x,z))
        {
            var from=selected.square;
            if(lanMode&&!lanHost)
            {
                if(selected.kind=='P'&&(z==0||z==7))
                {
                    promotionPending=true; remotePromotionPending=true;
                    pendingPromotionFrom=from; pendingPromotionTo=new Vector2Int(x,z);
                    ClearSelection(); status="Escolha a promoção para enviar ao anfitrião"; return;
                }
                if(SendMoveRequest(from.x,from.y,x,z,'\0')) { pendingLanMove=true; ClearSelection(); status="Lance enviado · aguardando anfitrião"; }
                return;
            }
            CommitMove(selected,x,z,'\0',true);
        }
        else { status="Movimento inválido"; }
    }

    private bool CommitMove(Piece moving,int x,int z,char promotion,bool broadcast)
    {
        if(moving==null||moving.white!=whiteToMove||!IsLegal(moving,x,z)) return false;
        var from=moving.square; var target=board[x,z];
        bool isPawnMove=moving.kind=='P';
        bool isCapture=target!=null||(isPawnMove&&x!=from.x&&enPassantSquare==new Vector2Int(x,z));
        halfmoveClock=(isPawnMove||isCapture)?0:halfmoveClock+1;
        if(target!=null) RemovePiece(target);
        if(isPawnMove&&x!=from.x&&target==null&&enPassantSquare==new Vector2Int(x,z))
        {
            var captured=board[x,from.y]; if(captured!=null) RemovePiece(captured); board[x,from.y]=null;
        }
        if(moving.kind=='K'&&Mathf.Abs(x-from.x)==2)
        {
            int rookFrom=x>from.x?7:0,rookTo=x>from.x?x-1:x+1;
            var rook=board[rookFrom,from.y]; board[rookFrom,from.y]=null;
            rook.square=new Vector2Int(rookTo,from.y); rook.hasMoved=true;
            board[rookTo,from.y]=rook; rook.visual.transform.localPosition=Pos(rookTo,from.y);
        }
        enPassantSquare=new Vector2Int(-1,-1);
        if(isPawnMove&&Mathf.Abs(z-from.y)==2) enPassantSquare=new Vector2Int(x,(z+from.y)/2);
        board[from.x,from.y]=null; moving.square=new Vector2Int(x,z); moving.hasMoved=true; board[x,z]=moving;
        moving.visual.transform.localPosition=Pos(x,z);

        if(isPawnMove&&(z==0||z==7))
        {
            pendingPromotionFrom=from; pendingPromotionTo=new Vector2Int(x,z);
            if(IsPromotionChoice(promotion))
            {
                PromotePiece(moving,promotion); FinishTurn();
                if(broadcast&&lanMode&&lanHost) SendMoveBroadcast(from.x,from.y,x,z,promotion);
            }
            else
            {
                promotionPending=true; remotePromotionPending=false; promotingPawn=moving;
                ClearSelection(); status="Escolha a peça para promover";
            }
            return true;
        }
        FinishTurn();
        if(broadcast&&lanMode&&lanHost) SendMoveBroadcast(from.x,from.y,x,z,'\0');
        return true;
    }

    private bool IsPromotionChoice(char choice)=>choice=='Q'||choice=='R'||choice=='B'||choice=='N';

    private void RemovePiece(Piece piece)
    {
        pieceViews.Remove(piece.visual);
        DestroySceneObject(piece.visual);
    }

    private void FinishTurn()
    {
        ClearSelection();
        promotionPending=false; promotingPawn=null;
        whiteToMove=!whiteToMove;
        RegisterCurrentPosition();
        UpdateGameStatus();
    }

    private bool IsLegal(Piece p,int x,int z)
    {
        if(!IsPseudoLegal(p,x,z)) return false;
        int dx=x-p.square.x;
        bool castle=p.kind=='K' && Mathf.Abs(dx)==2;
        if(castle)
        {
            if(IsInCheck(p.white) || KingWouldBeInCheckAt(p,p.square.x+Math.Sign(dx),p.square.y)) return false;
        }
        return !WouldLeaveKingInCheck(p,x,z);
    }

    private bool IsPseudoLegal(Piece p,int x,int z)
    {
        int dx=x-p.square.x,dz=z-p.square.y; var dest=board[x,z];
        if(dx==0&&dz==0 || (dest!=null&&(dest.white==p.white||dest.kind=='K'))) return false;
        switch(p.kind)
        {
            case 'P':
                int dir=p.white?1:-1,start=p.white?1:6;
                if(dx==0&&dest==null&&dz==dir) return true;
                if(dx==0&&dest==null&&p.square.y==start&&dz==2*dir&&board[x,p.square.y+dir]==null) return true;
                if(Mathf.Abs(dx)==1&&dz==dir&&dest!=null) return true;
                return Mathf.Abs(dx)==1&&dz==dir&&dest==null&&enPassantSquare==new Vector2Int(x,z)
                    &&board[x,p.square.y]!=null&&board[x,p.square.y].kind=='P'&&board[x,p.square.y].white!=p.white;
            case 'N': return (Mathf.Abs(dx)==1&&Mathf.Abs(dz)==2)||(Mathf.Abs(dx)==2&&Mathf.Abs(dz)==1);
            case 'K':
                if(Mathf.Abs(dx)<=1&&Mathf.Abs(dz)<=1) return true;
                if(dz!=0||p.square.x!=4||dx==0||Mathf.Abs(dx)!=2||p.hasMoved||p.square.y!=(p.white?0:7)) return false;
                int rookFile=dx>0?7:0; var rook=board[rookFile,p.square.y];
                if(rook==null||rook.kind!='R'||rook.white!=p.white||rook.hasMoved) return false;
                for(int file=p.square.x+Math.Sign(dx);file!=rookFile;file+=Math.Sign(dx)) if(board[file,p.square.y]!=null) return false;
                return true;
            case 'R': if(dx!=0&&dz!=0)return false; break;
            case 'B': if(Mathf.Abs(dx)!=Mathf.Abs(dz))return false; break;
            case 'Q': if(dx!=0&&dz!=0&&Mathf.Abs(dx)!=Mathf.Abs(dz))return false; break;
        }
        int sx=Math.Sign(dx),sz=Math.Sign(dz),cx=p.square.x+sx,cz=p.square.y+sz;
        while(cx!=x||cz!=z) { if(board[cx,cz]!=null)return false; cx+=sx;cz+=sz; }
        return true;
    }

    private bool WouldLeaveKingInCheck(Piece p,int x,int z)
    {
        var from=p.square; var captured=board[x,z];
        Piece epCaptured=null; bool enPassant=p.kind=='P'&&x!=from.x&&captured==null;
        if(enPassant) { epCaptured=board[x,from.y]; board[x,from.y]=null; }
        Piece rook=null; int rookFrom=-1,rookTo=-1; bool castle=p.kind=='K'&&Mathf.Abs(x-from.x)==2;
        if(castle)
        {
            rookFrom=x>from.x?7:0; rookTo=x>from.x?x-1:x+1; rook=board[rookFrom,from.y];
            board[rookFrom,from.y]=null; board[rookTo,from.y]=rook; rook.square=new Vector2Int(rookTo,from.y);
        }
        board[from.x,from.y]=null; board[x,z]=p; p.square=new Vector2Int(x,z);
        bool safe=!IsInCheck(p.white);
        board[from.x,from.y]=p; board[x,z]=captured; p.square=from;
        if(epCaptured!=null) board[x,from.y]=epCaptured;
        if(rook!=null) { board[rookTo,from.y]=null; board[rookFrom,from.y]=rook; rook.square=new Vector2Int(rookFrom,from.y); }
        return !safe;
    }

    private bool KingWouldBeInCheckAt(Piece king,int x,int z)
    {
        var from=king.square; board[from.x,from.y]=null; board[x,z]=king; king.square=new Vector2Int(x,z);
        bool attacked=IsInCheck(king.white);
        board[x,z]=null; board[from.x,from.y]=king; king.square=from;
        return attacked;
    }

    private bool IsInCheck(bool white)
    {
        for(int z=0;z<8;z++) for(int x=0;x<8;x++)
            if(board[x,z]!=null&&board[x,z].white==white&&board[x,z].kind=='K') return IsSquareAttacked(x,z,!white);
        return true;
    }

    private bool IsSquareAttacked(int x,int z,bool byWhite)
    {
        for(int py=0;py<8;py++) for(int px=0;px<8;px++)
        {
            var p=board[px,py]; if(p==null||p.white!=byWhite) continue;
            int dx=x-px,dz=z-py,adx=Mathf.Abs(dx),adz=Mathf.Abs(dz);
            if(p.kind=='P'&&adx==1&&dz==(p.white?1:-1)) return true;
            if(p.kind=='N'&&((adx==1&&adz==2)||(adx==2&&adz==1))) return true;
            if(p.kind=='K'&&adx<=1&&adz<=1&&(adx+adz)>0) return true;
            bool line=(p.kind=='Q'&&(dx==0||dz==0||adx==adz))||(p.kind=='R'&&(dx==0||dz==0))||(p.kind=='B'&&adx==adz);
            if(!line||(dx==0&&dz==0)) continue;
            int sx=Math.Sign(dx),sz=Math.Sign(dz),cx=px+sx,cz=py+sz;
            while(cx!=x||cz!=z) { if(board[cx,cz]!=null) break; cx+=sx;cz+=sz; }
            if(cx==x&&cz==z) return true;
        }
        return false;
    }

    private bool HasLegalMove(bool white)
    {
        for(int z=0;z<8;z++) for(int x=0;x<8;x++)
        {
            var p=board[x,z]; if(p==null||p.white!=white) continue;
            for(int tz=0;tz<8;tz++) for(int tx=0;tx<8;tx++) if(IsLegal(p,tx,tz)) return true;
        }
        return false;
    }

    private string PositionKey()
    {
        var key=new StringBuilder(80);
        for(int z=7;z>=0;z--) for(int x=0;x<8;x++)
        {
            var p=board[x,z];
            if(p==null) key.Append('.');
            else key.Append(p.white?char.ToUpperInvariant(p.kind):char.ToLowerInvariant(p.kind));
        }
        key.Append('|').Append(whiteToMove?'w':'b').Append('|').Append(CastlingRights()).Append('|').Append(EnPassantRight());
        return key.ToString();
    }

    private string CastlingRights()
    {
        var rights=new StringBuilder(4);
        var king=board[4,0];
        if(king!=null&&king.kind=='K'&&king.white&&!king.hasMoved)
        {
            var rook=board[7,0]; if(rook!=null&&rook.kind=='R'&&rook.white&&!rook.hasMoved) rights.Append('K');
            rook=board[0,0]; if(rook!=null&&rook.kind=='R'&&rook.white&&!rook.hasMoved) rights.Append('Q');
        }
        king=board[4,7];
        if(king!=null&&king.kind=='K'&&!king.white&&!king.hasMoved)
        {
            var rook=board[7,7]; if(rook!=null&&rook.kind=='R'&&!rook.white&&!rook.hasMoved) rights.Append('k');
            rook=board[0,7]; if(rook!=null&&rook.kind=='R'&&!rook.white&&!rook.hasMoved) rights.Append('q');
        }
        return rights.Length==0?"-":rights.ToString();
    }

    private string EnPassantRight()
    {
        if(enPassantSquare.x<0) return "-";
        int direction=whiteToMove?1:-1, pawnRank=enPassantSquare.y-direction;
        for(int x=enPassantSquare.x-1;x<=enPassantSquare.x+1;x+=2)
        {
            if(x<0||x>7) continue;
            var pawn=board[x,pawnRank];
            if(pawn!=null&&pawn.kind=='P'&&pawn.white==whiteToMove&&IsLegal(pawn,enPassantSquare.x,enPassantSquare.y))
                return string.Concat(File(enPassantSquare.x),enPassantSquare.y+1);
        }
        return "-";
    }

    private void RegisterCurrentPosition()
    {
        string key=PositionKey();
        repetitionCounts.TryGetValue(key,out int count);
        repetitionCounts[key]=count+1;
    }

    private bool CanClaimDraw()
    {
        repetitionCounts.TryGetValue(PositionKey(),out int repetitions);
        return halfmoveClock>=100||repetitions>=3;
    }

    private bool HasInsufficientMaterial()
    {
        int minorCount=0,bishopSquareColor=-1;
        bool onlyBishops=true;
        for(int z=0;z<8;z++) for(int x=0;x<8;x++)
        {
            var p=board[x,z]; if(p==null||p.kind=='K') continue;
            if(p.kind=='N') { minorCount++; onlyBishops=false; }
            else if(p.kind=='B')
            {
                minorCount++;
                int color=(x+z)&1;
                if(bishopSquareColor<0) bishopSquareColor=color;
                else if(color!=bishopSquareColor) onlyBishops=false;
            }
            else return false;
        }
        return minorCount<=1||(minorCount>0&&onlyBishops);
    }

    private void UpdateGameStatus()
    {
        bool check=IsInCheck(whiteToMove), hasMoves=HasLegalMove(whiteToMove);
        if(!hasMoves)
        {
            gameOver=true;
            status=check?"XEQUE-MATE · "+(whiteToMove?"Pretas vencem":"Brancas vencem"):"AFOGAMENTO · EMPATE";
            if(check) ShowCheckedKing();
            return;
        }
        repetitionCounts.TryGetValue(PositionKey(),out int repetitions);
        if(HasInsufficientMaterial()) { gameOver=true; status="EMPATE AUTOMÁTICO · MATERIAL INSUFICIENTE"; return; }
        if(halfmoveClock>=150) { gameOver=true; status="EMPATE AUTOMÁTICO · REGRA DOS 75 LANCES"; return; }
        if(repetitions>=5) { gameOver=true; status="EMPATE AUTOMÁTICO · QUINTA REPETIÇÃO"; return; }
        status=check?"XEQUE · "+(whiteToMove?"Brancas jogam":"Pretas jogam"):(whiteToMove?"Brancas jogam":"Pretas jogam");
        if(CanClaimDraw()) status+=" · EMPATE DISPONÍVEL";
        if(check) ShowCheckedKing();
    }

    private void ClaimDraw()
    {
        if(!CanClaimDraw()) return;
        if(lanMode&&!lanHost) { try { lan?.Send(new ChessLanMessage { type="claimDraw" }); status="Pedido de empate enviado ao anfitrião"; } catch(Exception e) { status=e.Message; } return; }
        gameOver=true;
        status=halfmoveClock>=100?"EMPATE REIVINDICADO · REGRA DOS 50 LANCES":"EMPATE REIVINDICADO · REPETIÇÃO TRIPLA";
        if(lanMode&&lanHost) SendGameOver(status);
    }

    private void Resign()
    {
        if(!gameStarted||gameOver) return;
        if(lanMode&&!lanHost) { try { lan?.Send(new ChessLanMessage { type="resign" }); status="Desistência enviada ao anfitrião"; } catch(Exception e) { status=e.Message; } return; }
        gameOver=true;
        bool resigningWhite=lanMode?localIsWhite:whiteToMove;
        status=(resigningWhite?"Brancas":"Pretas")+" desistiram · "+(resigningWhite?"Pretas":"Brancas")+" vencem";
        ClearSelection();
        if(lanMode&&lanHost) SendGameOver(status);
    }

    private void RestartGame(bool notifyPeer=true)
    {
        if(notifyPeer&&lanMode&&!lanHost) { try { lan?.Send(new ChessLanMessage { type="reset" }); status="Pedido de reinício enviado ao anfitrião"; } catch(Exception e) { status=e.Message; } return; }
        if(notifyPeer&&lanMode&&lanHost) { try { lan?.Send(new ChessLanMessage { type="reset" }); } catch { } }
        ClearSelection();
        foreach(var view in pieceViews) if(view!=null) DestroySceneObject(view);
        pieceViews.Clear();
        Array.Clear(board,0,board.Length);
        repetitionCounts.Clear();
        enPassantSquare=new Vector2Int(-1,-1);
        halfmoveClock=0; whiteToMove=true; gameOver=false; gameStarted=true;
        promotionPending=false; promotingPawn=null;
        menuOpen=false; status="Brancas começam";
        SetupPieces(); RegisterCurrentPosition();
    }

    private void ChoosePromotion(char promotedKind)
    {
        if(!promotionPending) return;
        if(remotePromotionPending)
        {
            if(SendMoveRequest(pendingPromotionFrom.x,pendingPromotionFrom.y,pendingPromotionTo.x,pendingPromotionTo.y,promotedKind))
            { remotePromotionPending=false; promotionPending=false; pendingLanMove=true; status="Promoção enviada · aguardando anfitrião"; }
            return;
        }
        if(promotingPawn==null) return;
        PromotePiece(promotingPawn,promotedKind);
        FinishTurn();
        if(lanMode&&lanHost) SendMoveBroadcast(pendingPromotionFrom.x,pendingPromotionFrom.y,pendingPromotionTo.x,pendingPromotionTo.y,promotedKind);
    }

    private void ShowCheckedKing()
    {
        for(int z=0;z<8;z++) for(int x=0;x<8;x++)
            if(board[x,z]!=null&&board[x,z].white==whiteToMove&&board[x,z].kind=='K')
            {
                var marker=GameObject.CreatePrimitive(PrimitiveType.Cylinder); marker.name="Rei em xeque";
                marker.transform.SetParent(boardRoot,false); marker.transform.localPosition=new Vector3(x-3.5f,.04f,z-3.5f);
                marker.transform.localScale=new Vector3(.9f,.018f,.9f); marker.GetComponent<Renderer>().sharedMaterial=captureMat;
                DestroySceneObject(marker.GetComponent<Collider>()); highlights.Add(marker); return;
            }
    }

    private void ShowMoves(Piece p)
    {
        ClearHighlights();
        for(int z=0;z<8;z++) for(int x=0;x<8;x++) if((board[x,z]==null||board[x,z].white!=p.white)&&IsLegal(p,x,z))
        {
            bool capture=board[x,z]!=null||(p.kind=='P'&&x!=p.square.x&&enPassantSquare==new Vector2Int(x,z));
            var h=GameObject.CreatePrimitive(capture?PrimitiveType.Cube:PrimitiveType.Cylinder); h.name=capture?"Casa de captura":"Movimento possível"; h.transform.SetParent(boardRoot,false);
            h.transform.localPosition=capture?new Vector3(x-3.5f,.008f,z-3.5f):new Vector3(x-3.5f,.035f,z-3.5f);
            h.transform.localScale=capture?new Vector3(.98f,.01f,.98f):new Vector3(.34f,.022f,.34f);
            h.GetComponent<Renderer>().sharedMaterial=capture?captureMat:highlightMat; DestroySceneObject(h.GetComponent<Collider>()); highlights.Add(h);
            if(capture)
            {
                Piece threatened=board[x,z];
                if(threatened==null&&p.kind=='P'&&x!=p.square.x&&enPassantSquare==new Vector2Int(x,z)) threatened=board[x,p.square.y];
                if(threatened!=null) TintCapturePiece(threatened);
            }
        }
    }

    private void TintCapturePiece(Piece piece)
    {
        if(piece==null||piece.visual==null) return;
        foreach(var renderer in piece.visual.GetComponentsInChildren<Renderer>())
        {
            if(renderer==null||captureTintOriginals.ContainsKey(renderer)) continue;
            var original=new MaterialPropertyBlock();
            renderer.GetPropertyBlock(original);
            captureTintOriginals.Add(renderer,original);
            var tinted=new MaterialPropertyBlock();
            tinted.SetColor("_BaseColor",new Color(1f,.16f,.13f,1f));
            tinted.SetColor("_Color",new Color(1f,.16f,.13f,1f));
            renderer.SetPropertyBlock(tinted);
        }
    }

    private void ClearCapturePieceTints()
    {
        foreach(var pair in captureTintOriginals)
            if(pair.Key!=null) pair.Key.SetPropertyBlock(pair.Value);
        captureTintOriginals.Clear();
    }

    private void ClearHighlights()
    {
        ClearCapturePieceTints();
        foreach(var h in highlights) if(h!=null) DestroySceneObject(h);
        highlights.Clear();
    }
    private void ClearSelection(){selected=null;ClearHighlights();}

    private void OnGUI()
    {
        var oldBackground=GUI.backgroundColor;
        if(joinPanelOpen) { DrawJoinPanel(); GUI.backgroundColor=oldBackground; return; }
        if(!gameStarted||menuOpen) { DrawMainMenu(); GUI.backgroundColor=oldBackground; return; }
        if(promotionPending) { DrawPromotionPanel(); return; }
        DrawGameHud();
        if(gameOver) DrawGameOverPanel();
        GUI.backgroundColor=oldBackground;
    }

    private static void DrawSolid(Rect rect,Color color)
    {
        Color old=GUI.color;
        GUI.color=color;
        GUI.DrawTexture(rect,Texture2D.whiteTexture,ScaleMode.StretchToFill);
        GUI.color=old;
    }

    private static void UILabel(Rect rect,string text,float size,FontStyle fontStyle,TextAnchor alignment,Color color)
    {
        var style=new GUIStyle(GUI.skin.label)
        {
            fontSize=Mathf.RoundToInt(size),fontStyle=fontStyle,alignment=alignment,wordWrap=true,
            normal={textColor=color}
        };
        GUI.Label(rect,text,style);
    }

    private static bool SolidButton(Rect rect,string text,Color color,float scale=1f)
    {
        var style=new GUIStyle(GUI.skin.button)
        {
            fontSize=Mathf.RoundToInt(16*scale),fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,
            wordWrap=true,padding=new RectOffset(Mathf.RoundToInt(8*scale),Mathf.RoundToInt(8*scale),4,4)
        };
        style.normal.background=Texture2D.whiteTexture;
        style.hover.background=Texture2D.whiteTexture;
        style.active.background=Texture2D.whiteTexture;
        style.focused.background=Texture2D.whiteTexture;
        style.normal.textColor=Color.white;
        style.hover.textColor=Color.white;
        style.active.textColor=Color.white;
        Color old=GUI.backgroundColor;
        GUI.backgroundColor=color;
        bool clicked=GUI.Button(rect,text,style);
        GUI.backgroundColor=old;
        return clicked;
    }

    private void DrawGameHud()
    {
        bool claimAvailable=!gameOver&&CanClaimDraw()&&!arAdjustingBoard;
        float scale=Mathf.Clamp(Screen.height/900f,.9f,1.25f), left=16*scale, gap=7*scale;
        float rowY=57*scale, buttonHeight=44*scale;
        int count=arMode&&arBoardPlaced&&!arAdjustingBoard?4:3;
        float width=(Screen.width-left*2-gap*(count-1))/count;
        float panelHeight=arAdjustingBoard?rowY+buttonHeight+56*scale:(claimAvailable?161:rowY+buttonHeight+14)*scale;
        DrawSolid(new Rect(10,10,Screen.width-20,panelHeight),new Color(.055f,.075f,.11f,.96f));
        UILabel(new Rect(20,15,Screen.width-40,32*scale),"XADREZ AR  ·  "+status,18*scale,FontStyle.Bold,TextAnchor.MiddleCenter,Color.white);
        float x=left;
        if(SolidButton(new Rect(x,rowY,width,buttonHeight),"MENU",new Color(.20f,.27f,.36f),scale)) { menuOpen=true; return; }
        x+=width+gap;
        if(!gameOver&&SolidButton(new Rect(x,rowY,width,buttonHeight),"DESISTIR",new Color(.68f,.20f,.22f),scale)) { Resign(); return; }
        x+=width+gap;
        if(SolidButton(new Rect(x,rowY,width,buttonHeight),"REINICIAR",new Color(.20f,.48f,.38f),scale)) { RestartGame(); return; }
        if(arMode&&arAdjustingBoard)
        {
            float controlY=rowY+buttonHeight+8*scale, controlW=(Screen.width-left*2-gap*2)/3;
            if(SolidButton(new Rect(left,controlY,controlW,38*scale),"TAMANHO −",new Color(.28f,.34f,.46f),scale)) { arBoardScale=Mathf.Max(.035f,arBoardScale-.007f); boardRoot.localScale=Vector3.one*arBoardScale; }
            if(SolidButton(new Rect(left+controlW+gap,controlY,controlW,38*scale),"TAMANHO +",new Color(.28f,.34f,.46f),scale)) { arBoardScale=Mathf.Min(.14f,arBoardScale+.007f); boardRoot.localScale=Vector3.one*arBoardScale; }
            if(SolidButton(new Rect(left+(controlW+gap)*2,controlY,controlW,38*scale),"CONFIRMAR",new Color(.15f,.52f,.39f),scale)) { arAdjustingBoard=false; status="Tabuleiro travado · arraste para girar"; AttachBoardToAnchor(new Pose(boardRoot.position,boardRoot.rotation),++anchorRequestId); }
        }
        else if(arMode&&arBoardPlaced&&!arAdjustingBoard)
        {
            x+=width+gap;
            if(SolidButton(new Rect(x,rowY,width,buttonHeight),arBoardPlaced?"REPOSICIONAR":"POSICIONAR",new Color(.22f,.39f,.68f),scale)) { BeginBoardPlacement(); return; }
        }
        if(claimAvailable&&SolidButton(new Rect(left,rowY+buttonHeight+8*scale,Screen.width-left*2,38*scale),"REIVINDICAR EMPATE",new Color(.35f,.39f,.48f),scale)) { ClaimDraw(); return; }
        UILabel(new Rect(12,Screen.height-80,Screen.width-24,24),$"Regra dos 50 lances: {Math.Min(halfmoveClock,100)}/100 meios-lances sem peão/captura",13*scale,FontStyle.Normal,TextAnchor.MiddleCenter,new Color(.94f,.94f,.96f));
        UILabel(new Rect(12,Screen.height-55,Screen.width-24,24),"Verde: movimento · Vermelho: captura · Rei ameaçado: vermelho",14*scale,FontStyle.Normal,TextAnchor.MiddleCenter,Color.white);
        UILabel(new Rect(12,Screen.height-31,Screen.width-24,24),"Toque para mover · arraste na horizontal para girar o tabuleiro",14*scale,FontStyle.Normal,TextAnchor.MiddleCenter,Color.white);
        if(arMode&&(!arBoardPlaced||arAdjustingBoard))
        {
            float s=36*scale, cx=Screen.width*.5f, cy=Screen.height*.5f;
            Color target=arPlacementHit?new Color(.1f,.95f,.45f):new Color(1f,.72f,.16f);
            DrawSolid(new Rect(cx-s*.5f,cy-s*.5f,s,s),new Color(target.r,target.g,target.b,.18f));
            DrawSolid(new Rect(cx-2,cy-s*.5f,4,s),target); DrawSolid(new Rect(cx-s*.5f,cy-2,s,4),target);
            UILabel(new Rect(20,Screen.height*.60f,Screen.width-40,84),arPlacementHit?"SUPERFÍCIE DETECTADA\nToque no retículo para posicionar":"Mova o celular devagar sobre a mesa\nAguarde o retículo ficar verde",18*scale,FontStyle.Bold,TextAnchor.MiddleCenter,Color.white);
        }
    }

    private void DrawMainMenu()
    {
        float scale=Mathf.Clamp(Screen.height/900f,.9f,1.25f);
        DrawSolid(new Rect(0,0,Screen.width,Screen.height),new Color(.025f,.035f,.055f,.96f));
        float width=Mathf.Min(560,Screen.width-32), height=Mathf.Min(Screen.height-32,lanMode&&!lanHost?590:700);
        var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        DrawSolid(panel,new Color(.075f,.095f,.135f));
        DrawSolid(new Rect(panel.x,panel.y,width,8*scale),new Color(.90f,.63f,.20f));
        UILabel(new Rect(panel.x+20,panel.y+28*scale,width-40,58*scale),"XADREZ AR",36*scale,FontStyle.Bold,TextAnchor.MiddleCenter,new Color(.98f,.78f,.34f));
        UILabel(new Rect(panel.x+24,panel.y+88*scale,width-48,50*scale),"PARTIDAS LOCAIS E EM REDE\nTabuleiro 3D · regras completas",16*scale,FontStyle.Normal,TextAnchor.MiddleCenter,new Color(.83f,.87f,.92f));
        float buttonX=panel.x+28*scale, buttonWidth=width-56*scale, buttonY=panel.y+156*scale, bh=58*scale, gap=12*scale;
        if(gameStarted&&!gameOver&&SolidButton(new Rect(buttonX,buttonY,buttonWidth,bh),"CONTINUAR PARTIDA",new Color(.15f,.52f,.39f),scale)) { menuOpen=false; return; }
        if(gameStarted&&!gameOver) buttonY+=bh+gap;
        if(SolidButton(new Rect(buttonX,buttonY,buttonWidth,bh),"JOGAR NESTE APARELHO",new Color(.16f,.48f,.36f),scale)) { StopLan(); RestartGame(false); return; }
        buttonY+=bh+gap;
        if(!lanMode && SolidButton(new Rect(buttonX,buttonY,buttonWidth,bh),"CRIAR SALA NA REDE WI-FI",new Color(.20f,.38f,.68f),scale)) { StartLanHost(); return; }
        if(!lanMode) buttonY+=bh+gap;
        if(SolidButton(new Rect(buttonX,buttonY,buttonWidth,bh),"BUSCAR PARTIDA NO WI-FI",new Color(.23f,.29f,.40f),scale)) { joinPanelOpen=true; menuOpen=false; manualIpEntry=false; StartLanDiscovery(); return; }
        if(lanMode&&!lanHost) {
            UILabel(new Rect(buttonX,buttonY,buttonWidth,38*scale),status,15*scale,FontStyle.Normal,TextAnchor.MiddleCenter,Color.white);
            buttonY+=44*scale;
            if(SolidButton(new Rect(buttonX,buttonY,buttonWidth,bh),"CANCELAR CONEXÃO",new Color(.68f,.20f,.22f),scale)) { StopLan(); menuOpen=true; return; }
        }
        if(lanMode&&lanHost) {
            UILabel(new Rect(buttonX,buttonY,buttonWidth,38*scale),status,15*scale,FontStyle.Normal,TextAnchor.MiddleCenter,Color.white);
            buttonY+=44*scale;
            if(SolidButton(new Rect(buttonX,buttonY,buttonWidth,bh),"ENCERRAR SALA LAN",new Color(.68f,.20f,.22f),scale)) { StopLan(); menuOpen=true; return; }
        }
        UILabel(new Rect(panel.x+24,panel.y+height-62*scale,width-48,46*scale),"LAN: os dois celulares precisam estar no mesmo Wi-Fi\nAnfitrião joga com as brancas",14*scale,FontStyle.Normal,TextAnchor.MiddleCenter,new Color(.78f,.82f,.88f));
    }

    private void DrawJoinPanel()
    {
        float scale=Mathf.Clamp(Screen.height/900f,.9f,1.2f);
        float width=Mathf.Min(520,Screen.width-32), height=Mathf.Min(Screen.height-32,570*scale);
        var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        DrawSolid(new Rect(0,0,Screen.width,Screen.height),new Color(.015f,.022f,.035f,.72f));
        DrawSolid(panel,new Color(.075f,.095f,.135f,.99f));
        DrawSolid(new Rect(panel.x,panel.y,width,7*scale),new Color(.90f,.63f,.20f));
        UILabel(new Rect(panel.x+20,panel.y+24*scale,width-40,44*scale),"PARTIDAS NO MESMO WI-FI",27*scale,FontStyle.Bold,TextAnchor.MiddleCenter,Color.white);
        UILabel(new Rect(panel.x+24,panel.y+72*scale,width-48,46*scale),"Conecte os dois celulares à mesma rede. Toque em uma sala para entrar.",16*scale,FontStyle.Normal,TextAnchor.MiddleCenter,new Color(.82f,.86f,.91f));

        float buttonX=panel.x+24*scale, buttonWidth=width-48*scale, buttonY=panel.y+132*scale, buttonHeight=50*scale;
        if(SolidButton(new Rect(buttonX,buttonY,buttonWidth,buttonHeight),"BUSCAR NOVAMENTE",new Color(.20f,.38f,.68f),scale)) StartLanDiscovery();
        buttonY+=buttonHeight+8*scale;
        UILabel(new Rect(buttonX,buttonY,buttonWidth,30*scale),discoveredHosts.Count==0?status:"SALAS ENCONTRADAS",15*scale,FontStyle.Bold,TextAnchor.MiddleCenter,new Color(.88f,.90f,.94f));
        buttonY+=32*scale;
        int visibleCount=Mathf.Min(discoveredHosts.Count,3);
        for(int i=0;i<visibleCount;i++)
        {
            string address=discoveredHosts[i];
            if(SolidButton(new Rect(buttonX,buttonY,buttonWidth,44*scale),"ENTRAR · " + address,new Color(.16f,.52f,.39f),scale))
            { hostAddress=address; joinPanelOpen=false; StartLanClient(); return; }
            buttonY+=50*scale;
        }

        float manualY=panel.y+height-(manualIpEntry?178:132)*scale;
        if(SolidButton(new Rect(buttonX,manualY,buttonWidth,40*scale),manualIpEntry?"OCULTAR IP MANUAL":"DIGITAR IP MANUALMENTE",new Color(.22f,.29f,.40f),scale)) manualIpEntry=!manualIpEntry;
        if(manualIpEntry)
        {
            hostAddress=GUI.TextField(new Rect(buttonX,manualY+46*scale,buttonWidth,38*scale),hostAddress);
            if(SolidButton(new Rect(buttonX,manualY+86*scale,buttonWidth,40*scale),"CONECTAR",new Color(.16f,.52f,.39f),scale))
            { joinPanelOpen=false; StartLanClient(); return; }
        }
        if(SolidButton(new Rect(buttonX,panel.y+height-48*scale,buttonWidth,38*scale),"VOLTAR",new Color(.22f,.29f,.40f),scale))
        { joinPanelOpen=false; StopLan(); menuOpen=true; }
    }

    private void DrawGameOverPanel()
    {
        float scale=Mathf.Clamp(Screen.height/900f,.9f,1.2f);
        DrawSolid(new Rect(0,0,Screen.width,Screen.height),new Color(.015f,.022f,.035f,.62f));
        float width=Mathf.Min(540,Screen.width-32), height=Mathf.Min(340*scale,Screen.height-32);
        var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        DrawSolid(panel,new Color(.075f,.095f,.135f,.96f));
        bool resignation=status.IndexOf("desistiram",StringComparison.OrdinalIgnoreCase)>=0;
        bool draw=status.IndexOf("empate",StringComparison.OrdinalIgnoreCase)>=0;
        Color accent=draw?new Color(.92f,.68f,.24f):new Color(.28f,.72f,.52f);
        DrawSolid(new Rect(panel.x,panel.y,width,7*scale),accent);
        string title=resignation?"DESISTÊNCIA":draw?"EMPATE":"FIM DE JOGO";
        UILabel(new Rect(panel.x+22,panel.y+25*scale,width-44,46*scale),title,29*scale,FontStyle.Bold,TextAnchor.MiddleCenter,Color.white);
        UILabel(new Rect(panel.x+28,panel.y+83*scale,width-56,Mathf.Min(94*scale,height*.32f)),status,19*scale,FontStyle.Normal,TextAnchor.MiddleCenter,new Color(.85f,.88f,.93f));
        float buttonWidth=width-64, buttonHeight=56*scale, buttonX=panel.x+32, buttonsY=panel.y+height-132*scale;
        if(SolidButton(new Rect(buttonX,buttonsY,buttonWidth,buttonHeight),"NOVA PARTIDA",new Color(.16f,.52f,.38f),scale)) { RestartGame(); return; }
        if(SolidButton(new Rect(buttonX,buttonsY+buttonHeight+12*scale,buttonWidth,buttonHeight),"VOLTAR AO MENU",new Color(.22f,.29f,.40f),scale)) menuOpen=true;
    }

    private void DrawPromotionPanel()
    {
        float width=Mathf.Min(400,Screen.width-32), height=210;
        var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        GUI.Box(panel,"",GUI.skin.window);
        GUI.Label(new Rect(panel.x+20,panel.y+24,width-40,46),"Escolha a promoção do peão",new GUIStyle(GUI.skin.label){fontSize=22,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        char[] choices={'Q','R','B','N'}; string[] names={"Dama","Torre","Bispo","Cavalo"};
        float gap=8, buttonWidth=(width-48-gap*3)/4, buttonY=panel.y+100;
        for(int i=0;i<choices.Length;i++)
            if(GUI.Button(new Rect(panel.x+24+i*(buttonWidth+gap),buttonY,buttonWidth,52),names[i])) { ChoosePromotion(choices[i]); return; }
    }

}
