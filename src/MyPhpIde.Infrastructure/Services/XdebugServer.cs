using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace MyPhpIde.Infrastructure.Services;

public record DebugVariable(string Name, string Type, string Value);

public class XdebugServer : IDisposable
{
    private TcpListener? _listener;
    private TcpClient? _activeClient;
    private NetworkStream? _activeStream;
    private CancellationTokenSource? _cts;
    private int _transactionId = 1;

    public bool IsListening { get; private set; }
    public bool IsSessionPaused { get; private set; }

    public event Action<string>? DebugLog;
    public event Action<string, int>? BreakHit;
    public event Action<List<DebugVariable>>? VariablesUpdated;
    public event Action? SessionEnded;

    public void StartListening(int port = 9003)
    {
        if (IsListening) return;

        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        IsListening = true;
        DebugLog?.Invoke($"[Xdebug] Ожидание подключений на 127.0.0.1:{port}...");

        _ = AcceptLoopAsync(_cts.Token);
    }

    public void StopListening()
    {
        IsListening = false;
        IsSessionPaused = false;
        _cts?.Cancel();
        try { _activeClient?.Close(); } catch { }
        try { _listener?.Stop(); } catch { }
        _activeClient = null;
        _activeStream = null;
        DebugLog?.Invoke("[Xdebug] Прослушивание остановлено.");
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(token);
                _ = HandleClientAsync(client, token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                DebugLog?.Invoke($"[Xdebug Ошибка сокета] {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        _activeClient = client;
        _activeStream = client.GetStream();
        DebugLog?.Invoke("[Xdebug] Сессия отладки подключена!");

        try
        {
            // Читаем стартовый пакет init от Xdebug
            string initXml = await ReadDbgpPacketAsync(_activeStream, token);
            if (!string.IsNullOrEmpty(initXml))
            {
                var doc = XDocument.Parse(initXml);
                string fileUri = doc.Root?.Attribute("fileuri")?.Value ?? "unknown";
                DebugLog?.Invoke($"[Xdebug] Точка входа: {Uri.UnescapeDataString(fileUri)}");
            }

            // Делаем первый шаг (step_into), чтобы остановиться на первой исполняемой строке скрипта
            await SendStepCommandAsync("step_into");
        }
        catch (Exception ex)
        {
            DebugLog?.Invoke($"[Xdebug Сессия] {ex.Message}");
            EndSession();
        }
    }

    public async Task SendStepCommandAsync(string command)
    {
        if (_activeStream == null || _activeClient == null || !_activeClient.Connected) return;

        try
        {
            int txId = _transactionId++;
            await WriteCommandAsync(_activeStream, $"{command} -i {txId}");
            string responseXml = await ReadDbgpPacketAsync(_activeStream, CancellationToken.None);

            if (string.IsNullOrEmpty(responseXml))
            {
                EndSession();
                return;
            }

            var doc = XDocument.Parse(responseXml);
            string status = doc.Root?.Attribute("status")?.Value ?? string.Empty;

            if (status == "break")
            {
                IsSessionPaused = true;
                var msgElem = doc.Root?.Element(XName.Get("message", "https://xdebug.org"));
                string file = msgElem?.Attribute("filename")?.Value ?? string.Empty;
                int line = int.TryParse(msgElem?.Attribute("lineno")?.Value, out var l) ? l : 1;

                BreakHit?.Invoke(Uri.UnescapeDataString(file), line);
                await FetchLocalVariablesAsync();
            }
            else if (status == "stopping" || status == "stopped")
            {
                EndSession();
            }
        }
        catch
        {
            EndSession();
        }
    }

    private async Task FetchLocalVariablesAsync()
    {
        if (_activeStream == null) return;

        int txId = _transactionId++;
        await WriteCommandAsync(_activeStream, $"context_get -i {txId} -d 0");
        string xml = await ReadDbgpPacketAsync(_activeStream, CancellationToken.None);
        if (string.IsNullOrEmpty(xml)) return;

        var vars = new List<DebugVariable>();
        var doc = XDocument.Parse(xml);

        foreach (var prop in doc.Descendants())
        {
            if (prop.Name.LocalName == "property")
            {
                string name = prop.Attribute("fullname")?.Value ?? prop.Attribute("name")?.Value ?? "";
                string type = prop.Attribute("type")?.Value ?? "mixed";
                string encoding = prop.Attribute("encoding")?.Value ?? "";
                string rawVal = prop.Value;

                if (encoding == "base64" && !string.IsNullOrEmpty(rawVal))
                {
                    try { rawVal = Encoding.UTF8.GetString(Convert.FromBase64String(rawVal)); } catch { }
                }

                vars.Add(new DebugVariable(name, type, rawVal));
            }
        }

        VariablesUpdated?.Invoke(vars);
    }

    private void EndSession()
    {
        IsSessionPaused = false;
        try { _activeClient?.Close(); } catch { }
        _activeClient = null;
        _activeStream = null;
        DebugLog?.Invoke("[Xdebug] Выполнение скрипта завершено.");
        SessionEnded?.Invoke();
    }

    private static async Task WriteCommandAsync(NetworkStream stream, string cmd)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(cmd + "\0");
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }

    private static async Task<string> ReadDbgpPacketAsync(NetworkStream stream, CancellationToken token)
    {
        // Формат DBGp: <длина>\0<XML>\0
        var lenBytes = new List<byte>();
        var single = new byte[1];
        while (true)
        {
            int read = await stream.ReadAsync(single, token);
            if (read == 0) return string.Empty;
            if (single[0] == 0) break;
            lenBytes.Add(single[0]);
        }

        if (!int.TryParse(Encoding.ASCII.GetString(lenBytes.ToArray()), out int length) || length <= 0)
            return string.Empty;

        byte[] buffer = new byte[length];
        int totalRead = 0;
        while (totalRead < length)
        {
            int r = await stream.ReadAsync(buffer.AsMemory(totalRead, length - totalRead), token);
            if (r == 0) return string.Empty;
            totalRead += r;
        }

        // Считываем завершающий нулевой байт
        await stream.ReadAsync(single, token);
return Encoding.UTF8.GetString(buffer);
}
public void Dispose()
{
StopListening();
GC.SuppressFinalize(this);
}
}
