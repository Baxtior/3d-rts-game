using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace LineOfFire.Network
{
    /// <summary>
    /// TCP-соединение с другим игроком. Сообщение = [длина int32][тип byte][данные].
    /// Приём идёт в отдельном потоке и складывает сообщения в очередь,
    /// а разбирает их главный поток Unity (через Poll), потому что объекты Unity трогать можно только из него.
    /// </summary>
    public class NetConnection
    {
        const int MaxMessageSize = 4 * 1024 * 1024;

        readonly TcpClient client;
        readonly NetworkStream stream;
        readonly Thread readThread;
        readonly ConcurrentQueue<byte[]> inbox = new ConcurrentQueue<byte[]>();
        readonly object writeLock = new object();
        volatile bool closed;

        public bool IsConnected => !closed;
        public string RemoteAddress { get; }
        public string Error { get; private set; }

        NetConnection(TcpClient tcp)
        {
            client = tcp;
            client.NoDelay = true; // маленькие сообщения отправляем сразу
            stream = client.GetStream();
            RemoteAddress = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
            readThread = new Thread(ReadLoop) { IsBackground = true, Name = "NetRead" };
            readThread.Start();
        }

        public static NetConnection FromAccepted(TcpClient tcp) => new NetConnection(tcp);

        /// <summary>Подключиться к хосту. Блокирует поток до 5 секунд — вызывать из фоновой задачи.</summary>
        public static NetConnection Connect(string host, int port)
        {
            var tcp = new TcpClient();
            IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
            {
                tcp.Close();
                throw new TimeoutException("хост не ответил за 5 секунд");
            }
            tcp.EndConnect(ar);
            return new NetConnection(tcp);
        }

        public void Send(MessageType type, byte[] payload)
        {
            if (closed) return;
            int length = 1 + (payload?.Length ?? 0);
            var header = new byte[5];
            BitConverter.GetBytes(length).CopyTo(header, 0);
            header[4] = (byte)type;
            try
            {
                lock (writeLock)
                {
                    stream.Write(header, 0, 5);
                    if (payload != null && payload.Length > 0) stream.Write(payload, 0, payload.Length);
                }
            }
            catch (Exception e)
            {
                Fail(e.Message);
            }
        }

        public void Send(MessageType type, Action<BinaryWriter> write)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                write(w);
                w.Flush();
                Send(type, ms.ToArray());
            }
        }

        /// <summary>Следующее принятое сообщение: первый байт — тип, дальше данные.</summary>
        public bool TryReceive(out byte[] message) => inbox.TryDequeue(out message);

        void ReadLoop()
        {
            var lengthBuffer = new byte[4];
            try
            {
                while (!closed)
                {
                    ReadExactly(lengthBuffer, 4);
                    int length = BitConverter.ToInt32(lengthBuffer, 0);
                    if (length <= 0 || length > MaxMessageSize) throw new IOException($"неверная длина сообщения {length}");
                    var message = new byte[length];
                    ReadExactly(message, length);
                    inbox.Enqueue(message);
                }
            }
            catch (Exception e)
            {
                Fail(closed ? null : e.Message);
            }
        }

        void ReadExactly(byte[] buffer, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, read, count - read);
                if (n <= 0) throw new IOException("соединение закрыто");
                read += n;
            }
        }

        void Fail(string message)
        {
            if (closed) return;
            Error = message;
            closed = true;
            try { client.Close(); } catch { /* уже закрыто */ }
            if (message != null) Debug.LogWarning($"[Net] Соединение потеряно: {message}");
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            try { client.Close(); } catch { /* уже закрыто */ }
        }
    }

    /// <summary>Ожидание подключения на хосте (в фоновом потоке).</summary>
    public class NetListener
    {
        readonly TcpListener listener;
        volatile NetConnection accepted;
        volatile string error;

        public NetConnection Accepted => accepted;
        public string Error => error;

        public NetListener(int port)
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            listener.BeginAcceptTcpClient(OnAccept, null);
        }

        void OnAccept(IAsyncResult ar)
        {
            try
            {
                TcpClient tcp = listener.EndAcceptTcpClient(ar);
                accepted = NetConnection.FromAccepted(tcp);
                listener.Stop(); // второй игрок не нужен
            }
            catch (ObjectDisposedException)
            {
                // ожидание отменили
            }
            catch (Exception e)
            {
                error = e.Message;
            }
        }

        public void Stop()
        {
            try { listener.Stop(); } catch { /* уже остановлен */ }
        }

        /// <summary>IPv4-адреса этого компьютера в локальной сети — их показываем хосту.</summary>
        public static string LocalAddresses()
        {
            var list = new System.Collections.Generic.List<string>();
            try
            {
                foreach (IPAddress a in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                    if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) list.Add(a.ToString());
            }
            catch (Exception)
            {
                // имя компьютера не разрешилось — покажем только localhost
            }
            if (list.Count == 0) list.Add("127.0.0.1");
            return string.Join(", ", list);
        }
    }

    public enum MessageType : byte
    {
        Hello = 1,      // зарезервировано
        Start = 2,      // хост → клиент: бой начинается (с версией протокола)
        Spawn = 3,      // хост → клиент: появился юнит или постройка
        Death = 4,      // хост → клиент: юнит погиб
        Snapshot = 5,   // хост → клиент: состояние боя
        Shot = 6,       // хост → клиент: выстрел (для трассера)
        Command = 7,    // клиент → хост: приказ
        Bye = 8,        // выход из боя
        FortSpawn = 9,  // хост → клиент: заложен окоп
        AbilityFx = 10  // хост → клиент: сработала способность генерала (для картинки)
    }
}
