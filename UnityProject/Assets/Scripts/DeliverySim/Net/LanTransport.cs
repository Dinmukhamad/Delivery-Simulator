using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>
    /// Сетевой транспорт LAN: TCP, сообщения — JSON с 4-байтовой длиной впереди.
    /// В Godot-версии был ENet (UDP 7777); в Unity без пакетов его нет, поэтому здесь TCP на том же порту 7777.
    /// Потоки только читают и пишут байты; вся игровая логика выполняется в главном потоке через Poll().
    /// </summary>
    public sealed class LanTransport
    {
        public const int MaxMessageBytes = 1 << 20;
        public const int ServerId = 1;

        public enum Kind { Connected, Disconnected, Message, ConnectFailed }

        public struct Packet
        {
            public Kind Kind;
            public int Peer;
            public Dictionary<string, object> Data;
        }

        sealed class Connection
        {
            public int Id;
            public TcpClient Client;
            public NetworkStream Stream;
            public readonly Queue<byte[]> Outgoing = new Queue<byte[]>();
            public readonly AutoResetEvent Signal = new AutoResetEvent(false);
            public volatile bool Closed;
            public Thread Reader;
            public Thread Writer;
        }

        readonly object _lock = new object();
        readonly Queue<Packet> _inbox = new Queue<Packet>();
        readonly Dictionary<int, Connection> _connections = new Dictionary<int, Connection>();
        TcpListener _listener;
        Thread _acceptThread;
        volatile bool _running;
        int _nextPeerId = 2;

        public bool IsServer { get; private set; }
        public bool Running { get { return _running; } }

        // --- Host ------------------------------------------------------------------------------

        public bool Host(int port, out string error)
        {
            Close();
            error = "";
            try
            {
                _listener = new TcpListener(IPAddress.Any, port);
                _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
                _listener.Start(8);
            }
            catch (Exception exception)
            {
                error = exception.Message;
                _listener = null;
                return false;
            }
            IsServer = true;
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "LanAccept" };
            _acceptThread.Start();
            return true;
        }

        void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (Exception)
                {
                    break;
                }
                if (!_running)
                {
                    client.Close();
                    break;
                }
                int id;
                lock (_lock)
                {
                    id = _nextPeerId++;
                }
                Start(id, client);
                Enqueue(new Packet { Kind = Kind.Connected, Peer = id });
            }
        }

        // --- Клиент ------------------------------------------------------------------------------

        public void Join(string address, int port, int timeoutMs)
        {
            Close();
            IsServer = false;
            _running = true;
            var thread = new Thread(() =>
            {
                var client = new TcpClient();
                try
                {
                    IAsyncResult attempt = client.BeginConnect(address, port, null, null);
                    if (!attempt.AsyncWaitHandle.WaitOne(timeoutMs) || !client.Connected)
                    {
                        client.Close();
                        Enqueue(new Packet { Kind = Kind.ConnectFailed });
                        return;
                    }
                    client.EndConnect(attempt);
                }
                catch (Exception)
                {
                    client.Close();
                    Enqueue(new Packet { Kind = Kind.ConnectFailed });
                    return;
                }
                if (!_running)
                {
                    client.Close();
                    return;
                }
                Start(ServerId, client);
                Enqueue(new Packet { Kind = Kind.Connected, Peer = ServerId });
            }) { IsBackground = true, Name = "LanConnect" };
            thread.Start();
        }

        // --- Общее ---------------------------------------------------------------------------------

        void Start(int id, TcpClient client)
        {
            client.NoDelay = true;
            client.SendTimeout = 5000;
            var connection = new Connection { Id = id, Client = client, Stream = client.GetStream() };
            lock (_lock)
            {
                _connections[id] = connection;
            }
            connection.Reader = new Thread(() => ReadLoop(connection)) { IsBackground = true, Name = "LanRead" + id };
            connection.Writer = new Thread(() => WriteLoop(connection)) { IsBackground = true, Name = "LanWrite" + id };
            connection.Reader.Start();
            connection.Writer.Start();
        }

        void ReadLoop(Connection connection)
        {
            var header = new byte[4];
            try
            {
                while (_running && !connection.Closed)
                {
                    if (!ReadExact(connection.Stream, header, 4))
                    {
                        break;
                    }
                    int length = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
                    if (length <= 0 || length > MaxMessageBytes)
                    {
                        break;
                    }
                    var body = new byte[length];
                    if (!ReadExact(connection.Stream, body, length))
                    {
                        break;
                    }
                    Dictionary<string, object> data = null;
                    try
                    {
                        data = MiniJson.ParseObject(Encoding.UTF8.GetString(body));
                    }
                    catch (Exception)
                    {
                        data = null;
                    }
                    if (data != null)
                    {
                        Enqueue(new Packet { Kind = Kind.Message, Peer = connection.Id, Data = data });
                    }
                }
            }
            catch (Exception)
            {
            }
            Drop(connection, true);
        }

        static bool ReadExact(NetworkStream stream, byte[] buffer, int length)
        {
            int read = 0;
            while (read < length)
            {
                int count = stream.Read(buffer, read, length - read);
                if (count <= 0)
                {
                    return false;
                }
                read += count;
            }
            return true;
        }

        void WriteLoop(Connection connection)
        {
            try
            {
                while (_running && !connection.Closed)
                {
                    connection.Signal.WaitOne(250);
                    while (true)
                    {
                        byte[] next;
                        lock (connection.Outgoing)
                        {
                            if (connection.Outgoing.Count == 0)
                            {
                                break;
                            }
                            next = connection.Outgoing.Dequeue();
                        }
                        connection.Stream.Write(next, 0, next.Length);
                    }
                }
            }
            catch (Exception)
            {
                Drop(connection, true);
            }
        }

        void Drop(Connection connection, bool notify)
        {
            bool removed;
            lock (_lock)
            {
                removed = _connections.ContainsKey(connection.Id) && _connections[connection.Id] == connection;
                if (removed)
                {
                    _connections.Remove(connection.Id);
                }
            }
            if (connection.Closed)
            {
                return;
            }
            connection.Closed = true;
            connection.Signal.Set();
            try
            {
                connection.Client.Close();
            }
            catch (Exception)
            {
            }
            if (removed && notify && _running)
            {
                Enqueue(new Packet { Kind = Kind.Disconnected, Peer = connection.Id });
            }
        }

        void Enqueue(Packet packet)
        {
            lock (_inbox)
            {
                _inbox.Enqueue(packet);
            }
        }

        /// <summary>Забирает все пришедшие пакеты (вызывать из главного потока).</summary>
        public List<Packet> Poll()
        {
            var result = new List<Packet>();
            lock (_inbox)
            {
                while (_inbox.Count > 0)
                {
                    result.Add(_inbox.Dequeue());
                }
            }
            return result;
        }

        public void Send(int peer, Dictionary<string, object> data)
        {
            Connection connection;
            lock (_lock)
            {
                if (!_connections.TryGetValue(peer, out connection))
                {
                    return;
                }
            }
            byte[] body = Encoding.UTF8.GetBytes(MiniJson.Serialize(data, false));
            if (body.Length > MaxMessageBytes)
            {
                Debug.LogWarning("DeliverySim LAN: message too large, dropped.");
                return;
            }
            var packet = new byte[body.Length + 4];
            packet[0] = (byte)(body.Length >> 24);
            packet[1] = (byte)(body.Length >> 16);
            packet[2] = (byte)(body.Length >> 8);
            packet[3] = (byte)body.Length;
            Buffer.BlockCopy(body, 0, packet, 4, body.Length);
            lock (connection.Outgoing)
            {
                // Медленный клиент не должен копить бесконечную очередь.
                if (connection.Outgoing.Count > 512)
                {
                    connection.Outgoing.Clear();
                }
                connection.Outgoing.Enqueue(packet);
            }
            connection.Signal.Set();
        }

        /// <summary>Закрывает соединение с одним клиентом, сначала дав отправить последние сообщения.</summary>
        public void DisconnectPeer(int peer)
        {
            Connection connection;
            lock (_lock)
            {
                if (!_connections.TryGetValue(peer, out connection))
                {
                    return;
                }
            }
            Drop(connection, false);
        }

        public void Close()
        {
            _running = false;
            if (_listener != null)
            {
                try
                {
                    _listener.Stop();
                }
                catch (Exception)
                {
                }
                _listener = null;
            }
            List<Connection> open;
            lock (_lock)
            {
                open = new List<Connection>(_connections.Values);
                _connections.Clear();
                _nextPeerId = 2;
            }
            foreach (Connection connection in open)
            {
                // Даём писателю шанс отправить последнее сообщение (например, отказ).
                connection.Signal.Set();
                connection.Closed = true;
                try
                {
                    connection.Client.Close();
                }
                catch (Exception)
                {
                }
            }
            lock (_inbox)
            {
                _inbox.Clear();
            }
        }
    }
}
