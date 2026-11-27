using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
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
    private Piece selected;
    private bool whiteToMove = true;
    private bool gameOver;
    private bool gameStarted;
    private bool menuOpen = true;
    private bool roomQrOpen;
    private bool joinPanelOpen;
    private bool promotionPending;
    private bool remotePromotionPending;
    private Piece promotingPawn;
    private Vector2Int pendingPromotionFrom, pendingPromotionTo;
    private int halfmoveClock;
    private Vector2Int enPassantSquare = new Vector2Int(-1,-1);
    private bool pointerActive, draggingBoard;
    private Vector2 pointerStart, pointerLast;
    private string status = "Brancas começam";
    private string roomCode = string.Empty;
    private string hostAddress = "192.168.1.2";
    private string hostIp = string.Empty;
    private Texture2D roomQrTexture;
    private LanChessTransport lan;
    private bool lanMode, lanHost, lanConnected, localIsWhite = true;
    private bool pendingLanMove;
    private bool arMode, arBoardPlaced;
    private const int LanPort = LanChessTransport.DefaultPort;
    private ARRaycastManager arRaycastManager;
    private static readonly List<ARRaycastHit> ArHits = new List<ARRaycastHit>();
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
            boardRoot.localScale=Vector3.one*.07f;
            boardRoot.gameObject.SetActive(false);
            status="Mova o celular para detectar uma mesa e toque na superfície";
        }
        SetupPieces();
        RegisterCurrentPosition();
    }

    private bool SetupARCameraRig()
    {
        if(Application.platform!=RuntimePlatform.Android) return false;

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
        arRaycastManager=originObject.AddComponent<ARRaycastManager>();

        cam.clearFlags=CameraClearFlags.Depth;
        cam.fieldOfView=60f;
        if(cam.GetComponent<ARCameraManager>()==null) cam.gameObject.AddComponent<ARCameraManager>();
        if(cam.GetComponent<ARCameraBackground>()==null) cam.gameObject.AddComponent<ARCameraBackground>();

        var poseDriver=cam.GetComponent<TrackedPoseDriver>();
        if(poseDriver==null) poseDriver=cam.gameObject.AddComponent<TrackedPoseDriver>();
        poseDriver.trackingType=TrackedPoseDriver.TrackingType.RotationAndPosition;
        poseDriver.updateType=TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        poseDriver.positionInput=new InputActionProperty(new InputAction("AR Camera Position",InputActionType.Value,"<XRHMD>/centerEyePosition",expectedControlType:"Vector3"));
        poseDriver.rotationInput=new InputActionProperty(new InputAction("AR Camera Rotation",InputActionType.Value,"<XRHMD>/centerEyeRotation",expectedControlType:"Quaternion"));
        poseDriver.ignoreTrackingState=true;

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
        if(!gameStarted||menuOpen||roomQrOpen||joinPanelOpen||promotionPending||gameOver) { pointerActive=false; draggingBoard=false; return; }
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
        if(arMode&&!arBoardPlaced) { TryPlaceBoardOnPlane(screenPosition); return; }
        HandleTap(screenPosition);
    }

    private void TryPlaceBoardOnPlane(Vector2 screenPosition)
    {
        if(arRaycastManager==null||!arRaycastManager.Raycast(screenPosition,ArHits,TrackableType.PlaneWithinPolygon))
        {
            status="Plano não localizado · mova o celular lentamente e tente novamente";
            return;
        }

        var hit=ArHits[0];
        Vector3 up=hit.pose.up;
        Vector3 forward=Vector3.ProjectOnPlane(Camera.main.transform.forward,up);
        if(forward.sqrMagnitude<.001f) forward=Vector3.ProjectOnPlane(Camera.main.transform.right,up);
        boardRoot.SetPositionAndRotation(hit.pose.position,Quaternion.LookRotation(forward.normalized,up));
        boardRoot.gameObject.SetActive(true);
        arBoardPlaced=true;
        status="Tabuleiro posicionado · toque nas peças para jogar";
    }

    private void PumpLanMessages()
    {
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
                        lanConnected=true; roomQrOpen=false;
                        lan.Send(new ChessLanMessage { type="welcome", room=roomCode });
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
            hostIp=LanChessTransport.GetLocalIPv4(); roomCode=Guid.NewGuid().ToString("N").Substring(0,8).ToUpperInvariant();
            RestartGame(false); roomQrOpen=true; CreateLanQr();
            status=string.IsNullOrEmpty(hostIp)?"Sala criada · descubra o IP deste aparelho":"Aguardando jogador em "+hostIp+":"+LanPort;
        }
        catch(Exception e) { StopLan(); status="Não foi possível abrir a sala LAN: "+e.Message; menuOpen=true; }
    }

    private void StartLanClient()
    {
        StopLan(); lan=new LanChessTransport(); lanMode=true; lanHost=false; lanConnected=false; localIsWhite=false;
        string address=hostAddress.Trim();
        if(address.StartsWith("XARLAN:",StringComparison.OrdinalIgnoreCase))
        {
            string[] invite=address.Split(':');
            if(invite.Length>=3) address=invite[1];
        }
        try { lan.Connect(address,LanPort); menuOpen=false; gameStarted=false; status="Conectando a "+address+":"+LanPort; }
        catch(Exception e) { status="Não foi possível conectar: "+e.Message; menuOpen=true; }
    }

    private void StopLan()
    {
        lan?.Dispose(); lan=null; lanMode=false; lanHost=false; lanConnected=false; localIsWhite=true; pendingLanMove=false;
    }

    private void CreateLanQr()
    {
        if(roomQrTexture!=null) DestroySceneObject(roomQrTexture);
        string payload="XARLAN:"+hostIp+":"+LanPort+":"+roomCode;
        roomQrTexture=QRCodeV1.CreateTexture(payload);
    }

    private void OnDestroy()
    {
        lan?.Dispose();
        if(roomQrTexture!=null) DestroySceneObject(roomQrTexture);
    }

    private bool IsPointerOverHud(Vector2 screenPosition)
    {
        float guiY=Screen.height-screenPosition.y;
        return guiY<150f||guiY>Screen.height-82f;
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
        menuOpen=false; roomQrOpen=false; status="Brancas começam";
        SetupPieces(); RegisterCurrentPosition();
    }

    private void CreateRoomQr()
    {
        roomCode=Guid.NewGuid().ToString("N").Substring(0,8).ToUpperInvariant();
        if(roomQrTexture!=null) DestroySceneObject(roomQrTexture);
        roomQrTexture=QRCodeV1.CreateTexture("XAR:"+roomCode);
        roomQrOpen=true;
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
            var h=GameObject.CreatePrimitive(PrimitiveType.Cylinder); h.name=capture?"Captura disponível":"Movimento possível"; h.transform.SetParent(boardRoot,false);
            h.transform.localPosition=new Vector3(x-3.5f,.035f,z-3.5f); h.transform.localScale=capture?new Vector3(.78f,.022f,.78f):new Vector3(.34f,.022f,.34f);
            h.GetComponent<Renderer>().sharedMaterial=capture?captureMat:highlightMat; DestroySceneObject(h.GetComponent<Collider>()); highlights.Add(h);
        }
    }
    private void ClearHighlights(){foreach(var h in highlights)if(h!=null)DestroySceneObject(h);highlights.Clear();}
    private void ClearSelection(){selected=null;ClearHighlights();}

    private void OnGUI()
    {
        var oldBackground=GUI.backgroundColor;
        if(roomQrOpen) { DrawRoomQrPanel(); return; }
        if(joinPanelOpen) { DrawJoinPanel(); GUI.backgroundColor=oldBackground; return; }
        if(!gameStarted||menuOpen) { DrawMainMenu(); GUI.backgroundColor=oldBackground; return; }
        if(promotionPending) { DrawPromotionPanel(); return; }
        DrawGameHud();
        if(gameOver) DrawGameOverPanel();
        GUI.backgroundColor=oldBackground;
    }

    private void DrawGameHud()
    {
        bool claimAvailable=!gameOver&&CanClaimDraw();
        GUI.Box(new Rect(12,12,Screen.width-24,claimAvailable?140:96),"");
        GUI.Label(new Rect(24,19,Screen.width-48,28),"XADREZ AR  ·  "+status,new GUIStyle(GUI.skin.label){fontSize=17,fontStyle=FontStyle.Bold,normal={textColor=Color.white}});
        float gap=6, buttonWidth=(Screen.width-40-gap*2)/3, y=58;
        if(GUI.Button(new Rect(20,y,buttonWidth,34),"Menu")) { menuOpen=true; return; }
        if(!gameOver&&GUI.Button(new Rect(20+buttonWidth+gap,y,buttonWidth,34),"Desistir")) { Resign(); return; }
        if(GUI.Button(new Rect(20+(buttonWidth+gap)*2,y,buttonWidth,34),"Reiniciar")) { RestartGame(); return; }
        if(claimAvailable&&GUI.Button(new Rect(20,98,Screen.width-40,34),"Reivindicar empate por 50 lances ou repetição")) { ClaimDraw(); return; }
        GUI.Label(new Rect(12,Screen.height-78,Screen.width-24,22),$"Regra dos 50 lances: {Math.Min(halfmoveClock,100)}/100 meios-lances sem peão/captura",new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=12,normal={textColor=Color.white}});
        GUI.Label(new Rect(12,Screen.height-54,Screen.width-24,24),"Verde: movimento · Vermelho: captura · Rei ameaçado: vermelho",new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=14,normal={textColor=Color.white}});
        GUI.Label(new Rect(12,Screen.height-30,Screen.width-24,24),"Toque para mover · arraste na horizontal para girar o tabuleiro",new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=14,normal={textColor=Color.white}});
        if(arMode&&!arBoardPlaced)
            GUI.Label(new Rect(20,Screen.height*.42f,Screen.width-40,66),"Mova o celular apontando para uma mesa.\nQuando um plano horizontal for detectado, toque nele para posicionar o tabuleiro.",new GUIStyle(GUI.skin.label){fontSize=17,fontStyle=FontStyle.Bold,wordWrap=true,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
    }

    private void DrawMainMenu()
    {
        Color old=GUI.backgroundColor; GUI.backgroundColor=new Color(.10f,.12f,.15f);
        float width=Mathf.Min(440,Screen.width-32), height=lanMode&&!lanHost?470:520;
        var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        GUI.Box(panel,"",GUI.skin.window);
        GUI.Label(new Rect(panel.x+20,panel.y+28,width-40,52),"XADREZ AR",new GUIStyle(GUI.skin.label){fontSize=32,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        GUI.Label(new Rect(panel.x+24,panel.y+82,width-48,42),"Partida local · regras completas · tabuleiro 3D",new GUIStyle(GUI.skin.label){fontSize=15,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        float buttonX=panel.x+40, buttonWidth=width-80, buttonY=panel.y+138;
        if(gameStarted&&!gameOver&&GUI.Button(new Rect(buttonX,buttonY,buttonWidth,48),"Continuar partida")) { menuOpen=false; return; }
        if(gameStarted&&!gameOver) buttonY+=58;
        if(!lanMode && GUI.Button(new Rect(buttonX,buttonY,buttonWidth,44),"Jogar local neste aparelho")) { RestartGame(); return; }
        if(!lanMode) buttonY+=52;
        if(!lanMode && GUI.Button(new Rect(buttonX,buttonY,buttonWidth,44),"Criar sala na rede Wi-Fi")) { StartLanHost(); return; }
        if(!lanMode) buttonY+=52;
        if(!lanMode && GUI.Button(new Rect(buttonX,buttonY,buttonWidth,44),"Entrar em sala LAN")) { joinPanelOpen=true; menuOpen=false; return; }
        if(lanMode&&!lanHost) {
            GUI.Label(new Rect(buttonX,buttonY,buttonWidth,30),status,new GUIStyle(GUI.skin.label){fontSize=14,alignment=TextAnchor.MiddleCenter,wordWrap=true,normal={textColor=Color.white}});
            buttonY+=38;
            if(GUI.Button(new Rect(buttonX,buttonY,buttonWidth,44),"Cancelar conexão")) { StopLan(); menuOpen=true; return; }
        }
        if(lanMode&&lanHost) {
            GUI.Label(new Rect(buttonX,buttonY,buttonWidth,30),status,new GUIStyle(GUI.skin.label){fontSize=14,alignment=TextAnchor.MiddleCenter,wordWrap=true,normal={textColor=Color.white}});
            buttonY+=38;
            if(GUI.Button(new Rect(buttonX,buttonY,buttonWidth,42),"Mostrar QR da sala")) { roomQrOpen=true; return; }
            buttonY+=48;
            if(GUI.Button(new Rect(buttonX,buttonY,buttonWidth,42),"Encerrar sala LAN")) { StopLan(); menuOpen=true; return; }
        }
        GUI.Label(new Rect(panel.x+24,panel.y+height-62,width-48,42),"LAN: ambos no mesmo Wi-Fi · host joga de brancas",new GUIStyle(GUI.skin.label){fontSize=13,wordWrap=true,alignment=TextAnchor.MiddleCenter,normal={textColor=new Color(.78f,.81f,.86f)}});
        GUI.backgroundColor=old;
    }

    private void DrawJoinPanel()
    {
        Color old=GUI.backgroundColor; GUI.backgroundColor=new Color(.10f,.12f,.15f);
        float width=Mathf.Min(440,Screen.width-32), height=300; var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        GUI.Box(panel,"",GUI.skin.window);
        GUI.Label(new Rect(panel.x+20,panel.y+25,width-40,44),"ENTRAR NA SALA LAN",new GUIStyle(GUI.skin.label){fontSize=24,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        GUI.Label(new Rect(panel.x+24,panel.y+86,width-48,42),"Digite o IPv4 do anfitrião ou cole o convite XARLAN. Porta: "+LanPort+".",new GUIStyle(GUI.skin.label){wordWrap=true,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        hostAddress=GUI.TextField(new Rect(panel.x+40,panel.y+138,width-80,38),hostAddress);
        if(GUI.Button(new Rect(panel.x+40,panel.y+194,width-80,42),"Conectar")) { joinPanelOpen=false; StartLanClient(); return; }
        if(GUI.Button(new Rect(panel.x+40,panel.y+244,width-80,34),"Voltar")) { joinPanelOpen=false; menuOpen=true; }
        GUI.backgroundColor=old;
    }

    private void DrawGameOverPanel()
    {
        float width=Mathf.Min(420,Screen.width-32), height=240;
        var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        GUI.Box(panel,"",GUI.skin.window);
        GUI.Label(new Rect(panel.x+20,panel.y+28,width-40,68),status,new GUIStyle(GUI.skin.label){fontSize=20,fontStyle=FontStyle.Bold,wordWrap=true,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        if(GUI.Button(new Rect(panel.x+40,panel.y+116,width-80,42),"Nova partida")) { RestartGame(); return; }
        if(GUI.Button(new Rect(panel.x+40,panel.y+166,width-80,38),"Voltar ao menu")) menuOpen=true;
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

    private void DrawRoomQrPanel()
    {
        float width=Mathf.Min(430,Screen.width-24), height=Mathf.Min(540,Screen.height-24);
        var panel=new Rect((Screen.width-width)*.5f,(Screen.height-height)*.5f,width,height);
        GUI.Box(panel,"",GUI.skin.window);
        GUI.Label(new Rect(panel.x+16,panel.y+18,width-32,42),"QR DA SALA LAN",new GUIStyle(GUI.skin.label){fontSize=24,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        if(roomQrTexture!=null) GUI.DrawTexture(new Rect(panel.x+(width-232)*.5f,panel.y+70,232,232),roomQrTexture,ScaleMode.ScaleToFit);
        GUI.Label(new Rect(panel.x+12,panel.y+308,width-24,28),"IP: "+hostIp+"   Porta: "+LanPort,new GUIStyle(GUI.skin.label){fontSize=17,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
        GUI.Label(new Rect(panel.x+12,panel.y+336,width-24,28),lanConnected?"Adversário conectado":"Aguardando jogador · Pretas entram",new GUIStyle(GUI.skin.label){fontSize=14,alignment=TextAnchor.MiddleCenter,normal={textColor=new Color(.8f,.85f,.9f)}});
        if(GUI.Button(new Rect(panel.x+28,panel.y+374,width-56,40),"Copiar convite LAN")) GUIUtility.systemCopyBuffer="XARLAN:"+hostIp+":"+LanPort+":"+roomCode;
        if(GUI.Button(new Rect(panel.x+28,panel.y+420,width-56,40),"Voltar ao menu")) { roomQrOpen=false; menuOpen=true; }
        GUI.Label(new Rect(panel.x+16,panel.y+466,width-32,54),"QR contém IP e código da sala. O segundo aparelho deve digitar o IP em Entrar em sala LAN. Ambos precisam estar na mesma rede Wi-Fi.",new GUIStyle(GUI.skin.label){fontSize=12,wordWrap=true,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}});
    }
}


