using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class ChessPrototypeRegressionCli
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static ChessPrototype game;
    private static GameObject root;
    private static Transform boardRoot;
    private static int checks;

    [MenuItem("Tools/Xadrez/Run chess regression checks")]
    public static void RunAll()
    {
        int exitCode = 0;
        try
        {
            SetupGame();
            TestTurnOrderAndReset();
            TestScholarMate();
            TestStalemate();
            TestCastling();
            TestEnPassant();
            TestPromotionChoices();
            TestFiftyMoveClaim();
            TestThreefoldAndFivefoldRepetition();
            TestRoomQrCapacity();
            Debug.Log("CHESS CHECKS PASSED: " + checks);
        }
        catch (Exception error)
        {
            exitCode = 1;
            Debug.LogException(error);
        }
        finally { Cleanup(); }
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        else EditorUtility.DisplayDialog(exitCode == 0 ? "Xadrez" : "Falha nas verificações",
            exitCode == 0 ? "Verificações aprovadas: " + checks : "Consulte o Console do Unity.", "OK");
    }

    private static void SetupGame()
    {
        root = new GameObject("Chess regression harness");
        game = root.AddComponent<ChessPrototype>();
        Call("MakeMaterials"); Call("BuildBoard"); Call("SetupPieces"); Call("RegisterCurrentPosition");
        boardRoot = (Transform)Field("boardRoot");
        Set("gameStarted", true); Set("menuOpen", false);
    }

    private static void TestTurnOrderAndReset()
    {
        Move(4,1,4,3);
        Check(!(bool)Field("whiteToMove"), "White's move must pass the turn to Black.");
        Move(4,6,4,4);
        Check((bool)Field("whiteToMove"), "Black's move must pass the turn to White.");
        Call("RestartGame");
        Check((bool)Field("whiteToMove"), "Restart must restore White to move.");
        Check(PieceAt(4,1)=='P' && PieceAt(4,6)=='P', "Restart must restore the starting pawns.");
    }

    private static void TestScholarMate()
    {
        Reset();
        Move(4,1,4,3); Move(4,6,4,4); Move(3,0,7,4); Move(1,7,2,5);
        Move(5,0,2,3); Move(6,7,5,5); Move(7,4,5,6);
        Check((bool)Field("gameOver"), "Scholar's mate must end the game.");
        Check(((string)Field("status")).Contains("XEQUE-MATE"), "Scholar's mate must report checkmate.");
    }

    private static void TestStalemate()
    {
        ResetToPosition("k7/8/1QK5/8/8/8/8/8 b - - 0 1");
        Call("UpdateGameStatus");
        Check((bool)Field("gameOver"), "A position with no legal moves must end the game.");
        Check(((string)Field("status")).Contains("AFOGAMENTO"), "The position must be reported as stalemate.");
    }

    private static void TestCastling()
    {
        Reset();
        Move(4,1,4,3); Move(0,6,0,5); Move(6,0,5,2); Move(0,5,0,4);
        Move(5,0,4,1); Move(0,4,0,3); Move(4,0,6,0);
        Check(PieceAt(6,0)=='K' && PieceAt(5,0)=='R', "Kingside castling must move both King and Rook.");
    }

    private static void TestEnPassant()
    {
        Reset();
        Move(4,1,4,3); Move(0,6,0,5); Move(4,3,4,4); Move(3,6,3,4); Move(4,4,3,5);
        Check(PieceAt(3,5)=='P' && PieceAt(3,4)=='.', "En passant must move the pawn and remove the captured pawn.");
    }

    private static void TestPromotionChoices()
    {
        ResetToPosition("7k/P7/8/8/8/8/8/K7 w - - 0 1");
        Move(0,6,0,7);
        Check((bool)Field("promotionPending"), "A pawn on the last rank must wait for a promotion choice.");
        Call("ChoosePromotion", 'N');
        Check(PieceAt(0,7)=='N', "The selected Knight promotion must be applied.");
        Check(!(bool)Field("whiteToMove"), "The turn must change after the promotion choice.");
    }

    private static void TestFiftyMoveClaim()
    {
        Reset();
        Set("halfmoveClock", 99);
        Move(6,0,5,2);
        Check((int)Field("halfmoveClock")==100, "A quiet move must advance the 50-move counter.");
        Check((bool)Call("CanClaimDraw"), "The draw claim must be available after 100 half-moves.");
        Call("ClaimDraw");
        Check((bool)Field("gameOver") && ((string)Field("status")).Contains("50 LANCES"), "Claiming the 50-move draw must end the game.");
    }

    private static void TestThreefoldAndFivefoldRepetition()
    {
        Reset();
        for(int i=0;i<2;i++) KnightCycle();
        Check((bool)Call("CanClaimDraw"), "Threefold repetition must be claimable.");
        Call("ClaimDraw");
        Check((bool)Field("gameOver"), "Claiming threefold repetition must end the game.");
        Reset();
        for(int i=0;i<4;i++) KnightCycle();
        Check((bool)Field("gameOver") && ((string)Field("status")).Contains("QUINTA REPETIÇÃO"), "Fivefold repetition must end the game automatically.");
    }

    private static void KnightCycle()
    {
        Move(6,0,5,2); Move(6,7,5,5); Move(5,2,6,0); Move(5,5,6,7);
    }

    private static void TestRoomQrCapacity()
    {
        var shortQr=QRCodeV1.CreateTexture("XAR:AB12CD34");
        Check(shortQr.width==232, "A short room QR must use version 1.");
        UnityEngine.Object.DestroyImmediate(shortQr);
        var lanQr=QRCodeV1.CreateTexture("XARLAN:192.168.1.100:47822:AB12CD34");
        Check(lanQr.width==296, "A LAN invitation QR must fit its address and port.");
        UnityEngine.Object.DestroyImmediate(lanQr);
    }

    private static void Reset()
    {
        Call("RestartGame"); Set("gameStarted", true); Set("menuOpen", false);
    }

    private static void ResetToPosition(string fen)
    {
        Reset();
        string[] parts=fen.Split(' ');
        string[] ranks=parts[0].Split('/');
        var board=(Array)Field("board");
        for(int x=0;x<8;x++) for(int z=0;z<8;z++) board.SetValue(null,x,z);
        var pieces=(IList)Field("pieceViews");
        while(pieces.Count>0)
        {
            var view=(GameObject)pieces[0]; pieces.RemoveAt(0);
            UnityEngine.Object.DestroyImmediate(view);
        }
        Type pieceType=board.GetType().GetElementType();
        for(int row=0;row<8;row++)
        {
            int x=0,z=7-row;
            foreach(char token in ranks[row])
            {
                if(char.IsDigit(token)) { x+=token-'0'; continue; }
                bool white=char.IsUpper(token); char kind=char.ToUpperInvariant(token);
                object piece=Activator.CreateInstance(pieceType,true);
                var view=new GameObject((white?"White ":"Black ")+kind); view.transform.SetParent(boardRoot,false);
                view.transform.localPosition=new Vector3(x-3.5f,.02f,z-3.5f);
                SetPieceField(piece,"kind",kind); SetPieceField(piece,"white",white); SetPieceField(piece,"hasMoved",true);
                SetPieceField(piece,"visual",view); SetPieceField(piece,"square",new Vector2Int(x,z));
                board.SetValue(piece,x,z); pieces.Add(view); x++;
            }
        }
        Set("whiteToMove",parts[1]=="w"); Set("gameOver",false); Set("promotionPending",false);
        Set("enPassantSquare",new Vector2Int(-1,-1)); Set("halfmoveClock",0);
        ((IDictionary)Field("repetitionCounts")).Clear(); Call("RegisterCurrentPosition");
    }

    private static void SetPieceField(object piece,string name,object value)
    {
        piece.GetType().GetField(name,PrivateInstance).SetValue(piece,value);
    }

    private static void Move(int fromX,int fromZ,int toX,int toZ)
    {
        var board=(Array)Field("board"); object piece=board.GetValue(fromX,fromZ);
        Check(piece!=null, "The source square must contain a piece.");
        Check((bool)GetPieceField(piece,"white")== (bool)Field("whiteToMove"), "Moves must alternate by side to move.");
        Set("selected",piece);
        Call("OnSquare",toX,toZ);
    }

    private static char PieceAt(int x,int z)
    {
        object piece=((Array)Field("board")).GetValue(x,z);
        return piece==null?'.':(char)GetPieceField(piece,"kind");
    }

    private static object GetPieceField(object piece,string name)=>piece.GetType().GetField(name,PrivateInstance).GetValue(piece);
    private static object Field(string name)=>typeof(ChessPrototype).GetField(name,PrivateInstance).GetValue(game);
    private static void Set(string name,object value)=>typeof(ChessPrototype).GetField(name,PrivateInstance).SetValue(game,value);
    private static object Call(string name,params object[] args)=>typeof(ChessPrototype).GetMethod(name,PrivateInstance).Invoke(game,args);

    private static void Check(bool condition,string message)
    {
        checks++;
        if(!condition) throw new InvalidOperationException(message);
    }

    private static void Cleanup()
    {
        if(boardRoot!=null) UnityEngine.Object.DestroyImmediate(boardRoot.gameObject);
        if(root!=null) UnityEngine.Object.DestroyImmediate(root);
    }
}
