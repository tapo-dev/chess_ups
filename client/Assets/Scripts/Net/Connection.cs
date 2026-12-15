using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

public enum NetEventKind { Connected, ConnectFailed, Line, Lost }

/// <summary>One event from the network thread for the main thread</summary>
public readonly struct NetEvent {
    public readonly NetEventKind Kind;
    public readonly string Text; // the received line, or an error message

    public NetEvent(NetEventKind kind, string text) {
        Kind = kind;
        Text = text;
    }
}

/// <summary>
/// One TCP connection to the server. A background thread connects and reads, the main thread
/// takes the results from a queue. Single use: one object per connection attempt.
/// Events: Connected or ConnectFailed, then Lines, then at most one Lost.
/// </summary>
public class Connection {
    const int ConnectTimeoutMs = 5000;
    const int MaxLineLength = 1024; // protocol limit, without the '\n'

    readonly ConcurrentQueue<NetEvent> events = new ConcurrentQueue<NetEvent>();
    Socket socket;
    NetworkStream stream;
    volatile bool closing; // set by Close(), read by the thread
    int lostReported;      // 1 once a Lost was queued, so there is never a second one

    // Connects on a background thread, returns at once
    public void Connect(string host, int port) {
        var thread = new Thread(() => Run(host, port));
        thread.IsBackground = true; // does not keep the app or play mode alive
        thread.Start();
    }

    public bool TryDequeue(out NetEvent ev) => events.TryDequeue(out ev);

    void Run(string host, int port) {
        if (!ConnectSocket(host, port))
            return;
        ReceiveLoop();
    }

    // Resolves the host and connects; queues Connected or ConnectFailed
    bool ConnectSocket(string host, int port) {
        try {
            // like getaddrinfo(): an IP stays as it is, a name gets looked up
            IPAddress ip = null;
            foreach (IPAddress candidate in Dns.GetHostAddresses(host)) {
                if (candidate.AddressFamily == AddressFamily.InterNetwork) { // IPv4
                    ip = candidate;
                    break;
                }
            }
            if (ip == null) {
                events.Enqueue(new NetEvent(NetEventKind.ConnectFailed, "No IPv4 address for " + host));
                return false;
            }

            // socket() + connect() with a timeout
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            IAsyncResult attempt = socket.BeginConnect(ip, port, null, null);
            if (!attempt.AsyncWaitHandle.WaitOne(ConnectTimeoutMs)) {
                socket.Close();
                if (!closing)
                    events.Enqueue(new NetEvent(NetEventKind.ConnectFailed, "Connection timed out"));
                return false;
            }
            socket.EndConnect(attempt); // throws if the connect failed, e.g. refused

            // Close() was called while we were connecting
            if (closing) {
                socket.Close();
                return false;
            }

            stream = new NetworkStream(socket, true); // true: closing the stream closes the socket too
            events.Enqueue(new NetEvent(NetEventKind.Connected, null));
            return true;
        } catch (SocketException e) {
            if (!closing)
                events.Enqueue(new NetEvent(NetEventKind.ConnectFailed, Describe(e)));
            return false;
        } catch (Exception e) { // nothing may escape the thread
            if (!closing)
                events.Enqueue(new NetEvent(NetEventKind.ConnectFailed, e.Message));
            return false;
        }
    }

    // Reads lines until the connection ends
    void ReceiveLoop() {
        byte[] buffer = new byte[1024];
        var pending = new StringBuilder(); // unfinished line, kept between reads
        try {
            while (true) {
                int count = stream.Read(buffer, 0, buffer.Length); // blocks until data arrives
                if (count == 0) {
                    Fail("Server closed the connection");
                    return;
                }
                for (int i = 0; i < count; i++) {
                    byte b = buffer[i];
                    if (b == '\n') {
                        events.Enqueue(new NetEvent(NetEventKind.Line, pending.ToString()));
                        pending.Clear();
                    } else if (b == '\r' || b > 127) {
                        Fail("Invalid data from server"); // the protocol is ASCII only, no '\r'
                        return;
                    } else {
                        pending.Append((char)b);
                        if (pending.Length > MaxLineLength) {
                            Fail("Message from server too long");
                            return;
                        }
                    }
                }
            }
        } catch (IOException) {
            // also thrown when Close() closes the stream; Fail ignores that case
            Fail("Connection lost");
        } catch (ObjectDisposedException) {
            // already closed by Close()
        } catch (Exception e) { // nothing may escape the thread
            Fail(e.Message);
        }
    }

    // Readable message for a failed connect
    static string Describe(SocketException e) {
        switch (e.SocketErrorCode) {
            case SocketError.HostNotFound:
            case SocketError.NoData:
                return "Server not found";
            case SocketError.ConnectionRefused:
                return "Connection refused (is the server running on that port?)";
            case SocketError.TimedOut:
                return "Connection timed out";
            case SocketError.NetworkUnreachable:
            case SocketError.HostUnreachable:
                return "Server unreachable";
            default:
                return e.Message;
        }
    }

    // Queues one Lost (not if we closed it ourselves) and closes the connection;
    // both threads can call it at once, Interlocked picks the one that reports
    void Fail(string reason) {
        if (!closing && Interlocked.Exchange(ref lostReported, 1) == 0)
            events.Enqueue(new NetEvent(NetEventKind.Lost, reason));
        Close();
    }

    // Sends one line (adds the '\n'); does nothing when not connected
    public void Send(string line) {
        if (stream == null || closing)
            return;
        byte[] bytes = Encoding.ASCII.GetBytes(line + "\n");
        try {
            stream.Write(bytes, 0, bytes.Length); // send()
        } catch (IOException) {
            Fail("Connection lost");
        } catch (ObjectDisposedException) {
            // already closed and reported
        }
    }

    // Safe to call twice, from both threads and while still connecting
    public void Close() {
        closing = true;
        stream?.Close(); // the blocked Read throws and the thread ends
        socket?.Close(); // still connecting, no stream yet
    }
}
