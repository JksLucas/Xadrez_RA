using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

[Serializable]
public sealed class ChessLanMessage
{
    public string type;
    public string room;
    public string promotion;
    public string text;
    public int fromX, fromZ, toX, toZ;
    public bool white;
}

/// <summary>Single-opponent TCP transport for devices on the same local Wi-Fi/LAN.</summary>
public sealed class LanChessTransport : IDisposable
{
    private readonly ConcurrentQueue<string> received = new ConcurrentQueue<string>();
    private readonly object sendLock = new object();
    private TcpListener listener;
    private TcpClient peer;
    private Thread worker;
    private volatile bool stopping;

    public bool IsHost { get; private set; }
    public volatile bool IsConnected;
    public const int DefaultPort = 47822;

    public void StartHost(int port = DefaultPort)
    {
        IsHost = true;
        listener = new TcpListener(IPAddress.Any, port);
        listener.Start(1);
        worker = new Thread(AcceptLoop) { IsBackground = true, Name = "Xadrez LAN host" };
        worker.Start();
    }

    public void Connect(string address, int port = DefaultPort)
    {
        IsHost = false;
        worker = new Thread(() => ConnectAndRead(address, port)) { IsBackground = true, Name = "Xadrez LAN client" };
        worker.Start();
    }

    private void AcceptLoop()
    {
        try
        {
            peer = listener.AcceptTcpClient();
            IsConnected = true;
            received.Enqueue("{\"type\":\"peerConnected\"}");
            ReadLoop(peer);
        }
        catch (Exception exception) { if (!stopping) QueueError(exception.Message); }
        finally { IsConnected = false; }
    }

    private void ConnectAndRead(string address, int port)
    {
        try
        {
            peer = new TcpClient(AddressFamily.InterNetwork);
            peer.NoDelay = true;
            peer.Connect(address, port);
            IsConnected = true;
            received.Enqueue("{\"type\":\"connected\"}");
            Send(new ChessLanMessage { type = "hello" });
            ReadLoop(peer);
        }
        catch (Exception exception) { if (!stopping) QueueError(exception.Message); }
        finally { IsConnected = false; }
    }

    private void ReadLoop(TcpClient connection)
    {
        try
        {
            using (var reader = new StreamReader(connection.GetStream(), Encoding.UTF8))
            {
                while (!stopping && connection.Connected)
                {
                    string line = reader.ReadLine();
                    if (line == null) break;
                    received.Enqueue(line);
                }
            }
        }
        catch (Exception exception) { if (!stopping) QueueError(exception.Message); }
        finally { received.Enqueue("{\"type\":\"disconnected\"}"); IsConnected = false; }
    }

    public void Send(ChessLanMessage message)
    {
        lock (sendLock)
        {
            if (peer == null || !peer.Connected) throw new IOException("A conexão LAN não está ativa.");
            byte[] bytes = Encoding.UTF8.GetBytes(UnityEngine.JsonUtility.ToJson(message) + "\n");
            NetworkStream stream = peer.GetStream();
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
    }

    public bool TryReceive(out ChessLanMessage message)
    {
        message = null;
        if (!received.TryDequeue(out string json)) return false;
        message = UnityEngine.JsonUtility.FromJson<ChessLanMessage>(json);
        return message != null;
    }

    private void QueueError(string message)
    {
        string safe = message.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        received.Enqueue("{\"type\":\"error\",\"text\":\"" + safe + "\"}");
    }

    public static string GetLocalIPv4()
    {
        string fallback = string.Empty;
        foreach (NetworkInterface network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up) continue;
            foreach (UnicastIPAddressInformation unicast in network.GetIPProperties().UnicastAddresses)
            {
                IPAddress address = unicast.Address;
                if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) continue;
                string value = address.ToString();
                if (value.StartsWith("192.168.") || value.StartsWith("10.")) return value;
                if (value.StartsWith("172."))
                {
                    string[] parts = value.Split('.');
                    if (parts.Length > 1 && int.TryParse(parts[1], out int second) && second >= 16 && second <= 31) return value;
                }
                if (fallback.Length == 0) fallback = value;
            }
        }
        return fallback;
    }

    public void Dispose()
    {
        stopping = true;
        IsConnected = false;
        try { listener?.Stop(); } catch { }
        try { peer?.Close(); } catch { }
        try { peer?.Dispose(); } catch { }
    }
}
