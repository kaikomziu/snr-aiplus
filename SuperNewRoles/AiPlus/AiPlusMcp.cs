using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SuperNewRoles.AiPlus.MiniJson;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime;

namespace SuperNewRoles.AiPlus;

/// <summary>
/// AI+ の MCP サーバー（Streamable HTTP のうち、JSON で返す最小限の形）。
/// 自分の PC（127.0.0.1）からだけ接続でき、ゲームの操作はメインスレッドで実行する。
/// </summary>
public static class AiPlusMcp
{
    public const int BasePort = 38710;
    private const string ProtocolVersion = "2025-06-18";

    public static int Port { get; private set; }
    public static bool Running => listener != null;
    public static string Url => $"http://127.0.0.1:{Port}/mcp";
    /// <summary>最後に AI から通信があった時刻（UTC）</summary>
    public static DateTime LastRequestUtc { get; private set; } = DateTime.MinValue;
    /// <summary>接続してきた AI の名前（initialize の clientInfo）</summary>
    public static string ClientName { get; private set; } = "";
    public static string LastError { get; private set; } = "";

    private static TcpListener listener;
    private static CancellationTokenSource cts;
    /// <summary>バージョン表示（メインスレッドで先に読んでおく）</summary>
    private static string serverVersion = "aiplus";
    private static readonly ConcurrentQueue<Action> mainQueue = new();

    public static void Start()
    {
        if (Running) return;
        LastError = "";
        try { serverVersion = Statics.VersionString + "-aiplus"; } catch { }
        for (int port = BasePort; port < BasePort + 10; port++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Loopback, port);
                l.Start();
                listener = l;
                Port = port;
                cts = new CancellationTokenSource();
                var token = cts.Token;
                // ゲームの中では非同期 I/O がうまく回らないので、専用スレッドで受け付ける
                var thread = new Thread(() => RunAttached(() => AcceptLoop(l, token))) { IsBackground = true, Name = "AiPlusMcp" };
                thread.Start();
                Logger.Info($"[AI+] MCP サーバーを開始しました: {Url}");
                return;
            }
            catch (SocketException)
            {
                // 使われているポートなら次を試す
            }
        }
        LastError = "空いているポートが見つかりませんでした";
    }

    public static void Stop()
    {
        if (!Running) return;
        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        listener = null;
        cts = null;
        Logger.Info("[AI+] MCP サーバーを止めました");
    }

    /// <summary>メインスレッド（HudManager.Update）から毎フレーム呼ぶ</summary>
    public static void RunPending()
    {
        int n = 0;
        while (n++ < 20 && mainQueue.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception e) { Logger.Error("[AI+] " + e); }
        }
    }

    /// <summary>ゲームの操作をメインスレッドで実行して結果を待つ</summary>
    private static JsonNode InvokeMain(Func<JsonNode> func)
    {
        var tcs = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        mainQueue.Enqueue(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception e) { tcs.SetException(e); }
        });
        if (!tcs.Task.Wait(15000))
            throw new AiPlusException("ゲームが応答しません（ロビーを離れたか、ゲームが止まっている可能性があります）");
        return tcs.Task.Result;
    }

    /// <summary>このスレッドをゲーム（IL2CPP）に登録してから動かす。登録しないと固まることがある</summary>
    private static void RunAttached(Action action)
    {
        IntPtr thread = IntPtr.Zero;
        try
        {
            if (IL2CPP.il2cpp_thread_current() == IntPtr.Zero)
                thread = IL2CPP.il2cpp_thread_attach(IL2CPP.il2cpp_domain_get());
        }
        catch { }
        try { action(); }
        catch (Exception e) { LastError = e.Message; Log("スレッドでエラー: " + e); }
        finally
        {
            if (thread != IntPtr.Zero)
            {
                try { IL2CPP.il2cpp_thread_detach(thread); } catch { }
            }
        }
    }

    private static void AcceptLoop(TcpListener l, CancellationToken token)
    {
        Log("受け付けスレッド開始");
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try { client = l.AcceptTcpClient(); }
            catch (Exception e) { Log("受け付け終了: " + e.Message); break; }
            Log("接続を受け取った");
            var t = new Thread(() => RunAttached(() => HandleClient(client))) { IsBackground = true, Name = "AiPlusMcpClient" };
            t.Start();
        }
    }

    // ───────── HTTP ─────────

    private static void HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 10000;
                client.SendTimeout = 10000;
                var stream = client.GetStream();
                bool ok = ReadRequest(stream, out string method, out string path, out var headers, out string body);
                Log($"リクエスト: {method} {path} ({body.Length} 文字)");
                if (!ok)
                {
                    WriteResponse(stream, 400, "Bad Request", null, null);
                    return;
                }

                // ブラウザのページからの接続（DNS リバインディングなど）は断る
                if (headers.TryGetValue("origin", out var origin) && !IsLocalOrigin(origin))
                {
                    WriteResponse(stream, 403, "Forbidden", null, null);
                    return;
                }

                string p = path.Split('?')[0].TrimEnd('/');
                if (p != "/mcp" && p != "")
                {
                    WriteResponse(stream, 404, "Not Found", null, null);
                    return;
                }
                if (method == "GET")
                {
                    // サーバーからのイベント配信（SSE）は使わない
                    WriteResponse(stream, 405, "Method Not Allowed", null, null, "Allow: POST\r\n");
                    return;
                }
                if (method == "DELETE")
                {
                    WriteResponse(stream, 200, "OK", null, null);
                    return;
                }
                if (method != "POST")
                {
                    WriteResponse(stream, 405, "Method Not Allowed", null, null, "Allow: POST\r\n");
                    return;
                }

                LastRequestUtc = DateTime.UtcNow;
                JsonNode response = HandleJsonRpcText(body);
                if (response == null)
                    WriteResponse(stream, 202, "Accepted", null, null);
                else
                    WriteResponse(stream, 200, "OK", "application/json", response.ToJsonString());
                Log("応答を返した");
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Log("通信でエラー: " + e);
            }
        }
    }

    private static void Log(string text)
    {
        try { Logger.Info("[AI+] " + text); } catch { }
    }

    private static bool IsLocalOrigin(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        return uri.Host is "127.0.0.1" or "localhost" or "[::1]" or "::1";
    }

    private static bool ReadRequest(Stream stream, out string method, out string path, out Dictionary<string, string> headers, out string body)
    {
        method = path = body = "";
        headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // ヘッダー部分（\r\n\r\n まで）を読む
        var head = new List<byte>();
        int matched = 0;
        while (head.Count < 64 * 1024)
        {
            int b = stream.ReadByte();
            if (b < 0) return false;
            head.Add((byte)b);
            matched = (b == '\r' || b == '\n') ? matched + 1 : 0;
            if (matched == 4 && head.Count >= 4 && head[^4] == '\r' && head[^3] == '\n') break;
        }
        string[] lines = Encoding.ASCII.GetString(head.ToArray()).Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length < 2) return false;
        method = first[0].ToUpperInvariant();
        path = first[1];
        foreach (var line in lines[1..])
        {
            int i = line.IndexOf(':');
            if (i > 0) headers[line[..i].Trim()] = line[(i + 1)..].Trim();
        }

        int length = 0;
        if (headers.TryGetValue("content-length", out var lenText)) int.TryParse(lenText, out length);
        if (length < 0 || length > 2 * 1024 * 1024) return false;
        var buf = new byte[length];
        int read = 0;
        while (read < length)
        {
            int r = stream.Read(buf, read, length - read);
            if (r <= 0) return false;
            read += r;
        }
        body = Encoding.UTF8.GetString(buf);
        return true;
    }

    private static void WriteResponse(Stream stream, int status, string reason, string contentType, string body, string extraHeaders = "")
    {
        byte[] bytes = body == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(body);
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {reason}\r\n");
        if (contentType != null) sb.Append($"Content-Type: {contentType}; charset=utf-8\r\n");
        sb.Append($"Content-Length: {bytes.Length}\r\n");
        sb.Append("Connection: close\r\n");
        sb.Append(extraHeaders);
        sb.Append("\r\n");
        byte[] headBytes = Encoding.ASCII.GetBytes(sb.ToString());
        stream.Write(headBytes, 0, headBytes.Length);
        if (bytes.Length > 0) stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    // ───────── JSON-RPC / MCP ─────────

    private static JsonNode HandleJsonRpcText(string body)
    {
        JsonNode node;
        try { node = JsonNode.Parse(body); }
        catch { return RpcError(null, -32700, "JSON が読めません"); }

        if (node is JsonArray batch)
        {
            var results = new JsonArray();
            foreach (var item in batch)
            {
                var r = HandleJsonRpc(item as JsonObject);
                if (r != null) results.Add(r);
            }
            return results.Count == 0 ? null : results;
        }
        return HandleJsonRpc(node as JsonObject);
    }

    private static JsonNode HandleJsonRpc(JsonObject req)
    {
        if (req == null) return RpcError(null, -32600, "リクエストの形が正しくありません");
        JsonNode id = Clone(req["id"]);
        string method = req["method"]?.GetValue<string>() ?? "";
        bool isNotification = id == null;
        try
        {
            JsonNode result;
            switch (method)
            {
                case "initialize":
                    ClientName = req["params"]?["clientInfo"]?["name"]?.GetValue<string>() ?? "AI";
                    string requested = req["params"]?["protocolVersion"]?.GetValue<string>();
                    result = new JsonObject
                    {
                        ["protocolVersion"] = string.IsNullOrEmpty(requested) ? ProtocolVersion : requested,
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                        ["serverInfo"] = new JsonObject { ["name"] = "snr-aiplus", ["version"] = serverVersion },
                        ["instructions"] = AiPlusTools.Instructions,
                    };
                    break;
                case "ping":
                    result = new JsonObject();
                    break;
                case "tools/list":
                    result = new JsonObject { ["tools"] = AiPlusTools.ToolList() };
                    break;
                case "tools/call":
                {
                    string name = req["params"]?["name"]?.GetValue<string>() ?? "";
                    var args = req["params"]?["arguments"] as JsonObject ?? new JsonObject();
                    // 他スレッドでもらった JSON はコピーしてからメインスレッドに渡す
                    var argsCopy = (JsonObject)Clone(args);
                    try
                    {
                        JsonNode content = InvokeMain(() => AiPlusTools.Call(name, argsCopy));
                        result = ToolResult(content.ToJsonString(), false);
                    }
                    catch (Exception e)
                    {
                        var inner = e is AggregateException ae && ae.InnerException != null ? ae.InnerException : e;
                        string msg = inner is AiPlusException ? inner.Message : $"{inner.GetType().Name}: {inner.Message}";
                        result = ToolResult(msg, true);
                    }
                    break;
                }
                default:
                    if (method.StartsWith("notifications/")) return null;
                    return isNotification ? null : RpcError(id, -32601, $"{method} はありません");
            }
            if (isNotification) return null;
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        }
        catch (Exception e)
        {
            return isNotification ? null : RpcError(id, -32603, e.Message);
        }
    }

    /// <summary>JSON のコピー（ゲームの .NET 6 には DeepClone がないので文字列を経由する）</summary>
    internal static JsonNode Clone(JsonNode node) => node == null ? null : JsonNode.Parse(node.ToJsonString());

    private static JsonObject ToolResult(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError,
    };

    private static JsonObject RpcError(JsonNode id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };
}

/// <summary>AI にそのまま見せてよいエラー</summary>
public class AiPlusException : Exception
{
    public AiPlusException(string message) : base(message) { }
}
