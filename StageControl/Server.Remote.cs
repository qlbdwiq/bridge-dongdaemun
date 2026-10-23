using System;
using System.IO;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace StageControl;

public sealed partial class Server
{
    static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    sealed record RemoteMessage(string Type, long Seq = 0, Input? Input = null, int Width = 1280, int Height = 720, bool Ack = false);

    // Both transports use the same authorization, ownership and native-input checks.
    int ApplyRemoteInput(string token, Input? input)
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            bool authenticated = sessions.TryGetValue(token, out var session) && session.Expires > now;
            if (!Rules.CanInput(authenticated, session?.Control == true, ui.Sharing, ui.InputEnabled, owner == token, lease > now)) return 423;
            if (input == null || input.Text == null || input.Text.Length > 4096 || !double.IsFinite(input.X) || !double.IsFinite(input.Y)) return 400;
            if (input.Kind == "mouse" && (input.Button < 0 || input.Button > 4 || input.Action is not ("move" or "down" or "up" or "wheel" or "hwheel") || (input.Monitor != "all" && !Array.Exists(Desktop.Monitors(), monitor => monitor.Id == input.Monitor)))) return 400;
            if (input.Kind == "key" && (input.Key == 0 || input.Key > 254)) return 400;
            switch (input.Kind)
            {
                case "mouse": Desktop.Mouse(input.Monitor, input.X, input.Y, input.Action, input.Button, Math.Clamp(input.Wheel, -1200, 1200)); break;
                case "key": Desktop.Key(input.Key, input.Down); break;
                case "text": Desktop.Text(input.Text); break;
                default: return 400;
            }
            lease = now.AddSeconds(15);
            return 200;
        }
    }

    async Task Stream(HttpContext context)
    {
        if (!Auth(context, false) || !context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 401; return; }
        string token = Token(context);
        if (sockets.ContainsKey(token)) { context.Response.StatusCode = 409; return; }
        string monitor = context.Request.Query["monitor"].ToString();
        if (monitor != "all" && !Array.Exists(Desktop.Monitors(), item => item.Id == monitor)) { context.Response.StatusCode = 400; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        if (!sockets.TryAdd(token, socket)) { socket.Abort(); return; }
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        using var writer = new SemaphoreSlim(1);
        int requestedWidth = int.TryParse(context.Request.Query["width"], out var width) ? Math.Clamp(width, 160, 2560) : 1280;
        int requestedHeight = int.TryParse(context.Request.Query["height"], out var height) ? Math.Clamp(height, 160, 2560) : 720;
        long acceptedSequence = 0;

        async Task SendJson(object value)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, WireJson);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await writer.WaitAsync(timeout.Token);
            try { await socket.SendAsync(bytes, WebSocketMessageType.Text, true, timeout.Token); }
            finally { writer.Release(); }
        }

        var receive = Task.Run(async () =>
        {
            var buffer = new byte[4096];
            try
            {
                while (!cancel.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    using var memory = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancel.Token);
                        if (result.MessageType == WebSocketMessageType.Close) return;
                        if (result.MessageType != WebSocketMessageType.Text || memory.Length + result.Count > 32768) throw new InvalidDataException("잘못된 원격 메시지");
                        memory.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);
                    if (!Auth(context, false)) return;
                    var message = JsonSerializer.Deserialize<RemoteMessage>(memory.ToArray(), WireJson);
                    if (message == null) continue;
                    if (message.Type == "viewport")
                    {
                        Volatile.Write(ref requestedWidth, Math.Clamp(message.Width, 160, 2560));
                        Volatile.Write(ref requestedHeight, Math.Clamp(message.Height, 160, 2560));
                    }
                    else if (message.Type == "release")
                    {
                        lock (gate) { if (owner == token) ReleaseControl(); }
                    }
                    else if (message.Type == "keepalive")
                    {
                        bool valid = await UI(() =>
                        {
                            lock (gate)
                            {
                                if (!Auth(context, true) || !ui.InputEnabled || owner != token || lease <= DateTimeOffset.UtcNow) return false;
                                lease = DateTimeOffset.UtcNow.AddSeconds(15); return true;
                            }
                        });
                        await SendJson(new { type = "lease", control = valid });
                    }
                    else if (message.Type == "input")
                    {
                        int status;
                        try { status = await UI(() => ApplyRemoteInput(token, message.Input)); }
                        catch (Exception ex) { Store.Log("원격 입력 거부: " + ex.Message); status = 500; }
                        if (status == 200) Interlocked.Exchange(ref acceptedSequence, message.Seq);
                        if (message.Ack || status != 200) await SendJson(new { type = "inputAck", seq = message.Seq, status });
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Store.Log("원격 수신 종료: " + ex.Message); }
            finally { cancel.Cancel(); }
        });

        try
        {
            double networkScale = 1;
            while (Auth(context, false) && socket.State == WebSocketState.Open && !cancel.IsCancellationRequested)
            {
                if (monitor != "all" && !Array.Exists(Desktop.Monitors(), item => item.Id == monitor)) throw new InvalidOperationException("선택한 모니터의 연결이 해제되었습니다");
                var start = System.Diagnostics.Stopwatch.StartNew();
                int maxWidth = Math.Max(160, (int)(Volatile.Read(ref requestedWidth) * networkScale));
                int maxHeight = Math.Max(160, (int)(Volatile.Read(ref requestedHeight) * networkScale));
                var frame = Desktop.Capture(monitor, maxWidth, maxHeight);
                Desktop.CursorState cursor;
                long sequence;
                lock (gate) { cursor = Desktop.Cursor(frame.Bounds); sequence = Interlocked.Read(ref acceptedSequence); }
                byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    type = "frame", sourceWidth = frame.Bounds.Width, sourceHeight = frame.Bounds.Height,
                    width = frame.Size.Width, height = frame.Size.Height, cursor, seq = sequence
                }, WireJson);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await writer.WaitAsync(timeout.Token);
                try
                {
                    await socket.SendAsync(metadata, WebSocketMessageType.Text, true, timeout.Token);
                    await socket.SendAsync(frame.Jpeg, WebSocketMessageType.Binary, true, timeout.Token);
                }
                finally { writer.Release(); }
                if (start.ElapsedMilliseconds > 160) networkScale = Math.Max(.35, networkScale * .85);
                else if (start.ElapsedMilliseconds < 65) networkScale = Math.Min(1, networkScale + .01);
                await Task.Delay(Math.Max(1, 50 - (int)start.ElapsedMilliseconds), cancel.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Store.Log("스트림 종료: " + ex.Message); }
        finally
        {
            cancel.Cancel(); socket.Abort(); sockets.TryRemove(token, out _);
            lock (gate) { if (owner == token) ReleaseControl(); }
            await receive;
        }
    }
}
