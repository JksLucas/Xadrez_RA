using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Collections.Generic;

[Serializable]
public sealed class ChessLanMessage
{
    public string type;
    public string promotion;
    public string text;
    public int fromX, fromZ, toX, toZ;
    public bool white;
}

/// <summary>Single-opponent TCP transport for devices on the same local Wi-Fi/LAN.</summary>
public sealed class LanChessTransport : IDisposable
{
    private readonly ConcurrentQueue<string> received = new ConcurrentQueue<string>();
    private readonly ConcurrentQueue<string> discoveredHosts = new ConcurrentQueue<string>();
    private readonly object sendLock = new object();
    private TcpListener listener;
    private TcpClient peer;
    private Thread worker;
    private Thread discoveryWorker;
    private UdpClient discoverySocket;
    private volatile bool stopping;

    public bool IsHost { get; private set; }
    public volatile bool IsConnected;
    public volatile bool DiscoveryCompleted;
    public const int DefaultPort = 47822;
    public const int DiscoveryPort = 47823;

    public void StartHost(int port = DefaultPort)
    {
        IsHost = true;
        listener = new TcpListener(IPAddress.Any, port);
        listener.Start(1);
        worker = new Thread(AcceptLoop) { IsBackground = true, Name = "Xadrez LAN host" };
        worker.Start();
        discoveryWorker = new Thread(RespondToDiscovery) { IsBackground = true, Name = "Xadrez LAN discovery host" };
        discoveryWorker.Start();
    }

    public void StartDiscovery()
    {
        discoveryWorker = new Thread(SearchForHosts) { IsBackground = true, Name = "Xadrez LAN discovery client" };
        discoveryWorker.Start();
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

    private void RespondToDiscovery()
    {
        try
        {
            discoverySocket = new UdpClient(DiscoveryPort);
            IPEndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            while (!stopping)
            {
                byte[] request = discoverySocket.Receive(ref sender);
                if (Encoding.UTF8.GetString(request) != "XADREZ_AR_DISCOVER") continue;
                string responseText = "XADREZ_AR_HOST|" + DefaultPort;
                byte[] response = Encoding.UTF8.GetBytes(responseText);
                discoverySocket.Send(response, response.Length, sender);
            }
        }
        catch (ObjectDisposedException) { }
        catch (SocketException) { if (!stopping) QueueError("A descoberta de salas foi interrompida."); }
        catch (Exception exception) { if (!stopping) QueueError(exception.Message); }
    }

    private void SearchForHosts()
    {
        try
        {
            using (var client = new UdpClient())
            {
                client.EnableBroadcast = true;
                client.Client.ReceiveTimeout = 350;
                byte[] request = Encoding.UTF8.GetBytes("XADREZ_AR_DISCOVER");
                var destinations = new List<IPAddress> { IPAddress.Broadcast };
                foreach (NetworkInterface network in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (network.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation unicast in network.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask == null) continue;
                        byte[] address = unicast.Address.GetAddressBytes();
                        byte[] mask = unicast.IPv4Mask.GetAddressBytes();
                        var broadcast = new byte[4];
                        for (int i = 0; i < broadcast.Length; i++) broadcast[i] = (byte)(address[i] | (byte)~mask[i]);
                        var candidate = new IPAddress(broadcast);
                        if (!destinations.Contains(candidate)) destinations.Add(candidate);
                    }
                }

                var endpoint = new IPEndPoint(IPAddress.Any, DiscoveryPort);
                for (int attempt = 0; attempt < 8 && !stopping; attempt++)
                {
                    foreach (var destination in destinations)
                    {
                        var target = new IPEndPoint(destination, DiscoveryPort);
                        client.Send(request, request.Length, target);
                    }

                    DateTime receiveUntil = DateTime.UtcNow.AddMilliseconds(550);
                    while (!stopping && DateTime.UtcNow < receiveUntil)
                    {
                        try
                        {
                            byte[] response = client.Receive(ref endpoint);
                            string[] parts = Encoding.UTF8.GetString(response).Split('|');
                            if (parts.Length >= 2 && parts[0] == "XADREZ_AR_HOST" && endpoint.Address.AddressFamily == AddressFamily.InterNetwork)
                                discoveredHosts.Enqueue(endpoint.Address.ToString());
                        }
                        catch (SocketException exception)
                        {
                            if (exception.SocketErrorCode != SocketError.TimedOut && exception.SocketErrorCode != SocketError.WouldBlock) throw;
                        }
                    }
                }
            }
        }
        catch (ObjectDisposedException) { }
        catch (Exception exception) { if (!stopping) QueueError("Busca de salas falhou: " + exception.Message); }
        finally { DiscoveryCompleted = true; }
    }

    public bool TryReceiveDiscoveredHost(out string address) => discoveredHosts.TryDequeue(out address);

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
        try { discoverySocket?.Close(); } catch { }
        try { discoverySocket?.Dispose(); } catch { }
        try { peer?.Close(); } catch { }
        try { peer?.Dispose(); } catch { }
    }
}
