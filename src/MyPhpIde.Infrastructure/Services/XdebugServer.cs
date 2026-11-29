using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Serilog;

namespace MyPhpIde.Infrastructure.Services;

public record DebugVariable(string Name, string Type, string Value);

public class XdebugServer : IDisposable
{
    private TcpListener? _listener;
    private TcpClient? _activeClient;
    private NetworkStream? _activeStream;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    private int _transactionId;
    private bool _disposed;

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _stateLock = new();

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RunCommandTimeout = TimeSpan.FromMinutes(2);
    private const int MaxPacketSize = 10 * 1024 * 1024;

    public bool IsListening { get; private set; }
    public bool IsSessionPaused { get; private set; }

    public event Action<string>? DebugLog;
    public event Action<string, int>? BreakHit;
    public event Action<List<DebugVariable>>? VariablesUpdated;
    public event Action? SessionEnded;

    public void StartListening(int port = 9003)
    {
        if (_disposed || IsListening)
            return;

        _cts = new CancellationTokenSource();
        _transactionId = 0;

        try
        {
            _listener = new TcpListener(IPAddress.Loopback, port);
            _listener.Start();

            IsListening = true;
            EmitLog($"[Xdebug] Ожидание подключений на 127.0.0.1:{port}...");

            CancellationToken token = _cts.Token;
            _acceptTask = Task.Run(() => AcceptLoopAsync(token));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[Xdebug] Ошибка запуска listener");
            EmitLog($"[Xdebug] Ошибка запуска: {ex.Message}");
            StopListening();
        }
    }

    public void StopListening()
    {
        IsListening = false;
        IsSessionPaused = false;

        CancellationTokenSource? cts = _cts;
        TcpListener? listener = _listener;
        Task? acceptTask = _acceptTask;

        _cts = null;
        _listener = null;
        _acceptTask = null;

        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }

        EndSessionInternal(reason: "прослушивание остановлено");

        try
        {
            if (acceptTask is { IsCompleted: false })
                acceptTask.Wait(TimeSpan.FromMilliseconds(700));
        }
        catch { }

        try { cts?.Dispose(); } catch { }

        EmitLog("[Xdebug] Прослушивание остановлено.");
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpListener? listener = _listener;
            if (listener == null)
                break;

            try
            {
                TcpClient client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = HandleClientSafeAsync(client, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                if (!token.IsCancellationRequested)
                    EmitLog($"[Xdebug Ошибка сокета] {ex.Message}");

                break;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[Xdebug] Неожиданная ошибка в AcceptLoop");
                EmitLog($"[Xdebug] Ошибка: {ex.Message}");

                try
                {
                    await Task.Delay(100, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleClientSafeAsync(TcpClient client, CancellationToken token)
    {
        try
        {
            await HandleClientAsync(client, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            EndSessionInternal(client);
            TryDisposeClientIfNotActive(client);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Xdebug] Ошибка в HandleClient");
            EmitLog($"[Xdebug Сессия] Ошибка: {ex.Message}");

            EndSessionInternal(client);
            TryDisposeClientIfNotActive(client);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        EndSessionInternal(reason: "новое подключение Xdebug");

        NetworkStream stream = client.GetStream();

        string initXml = await ReadDbgpPacketAsync(stream, token).ConfigureAwait(false);

        lock (_stateLock)
        {
            _activeClient = client;
            _activeStream = stream;
            IsSessionPaused = false;
        }

        EmitLog("[Xdebug] Сессия отладки подключена!");

        if (!string.IsNullOrEmpty(initXml))
        {
            try
            {
                XDocument doc = XDocument.Parse(initXml);
                string fileUri = doc.Root?.Attribute("fileuri")?.Value ?? "unknown";
                EmitLog($"[Xdebug] Точка входа: {Uri.UnescapeDataString(fileUri)}");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[Xdebug] Ошибка парсинга init-пакета");
                EmitLog($"[Xdebug] Некорректный init-пакет: {ex.Message}");
            }
        }

        await SendStepCommandAsync("step_into", token).ConfigureAwait(false);
    }

    public async Task SendStepCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        if (_disposed)
            return;

        TcpClient? client;
        NetworkStream? stream;

        lock (_stateLock)
        {
            client = _activeClient;
            stream = _activeStream;
        }

        if (client == null || stream == null || !client.Connected)
            return;

        TimeSpan timeout = command.Equals("run", StringComparison.OrdinalIgnoreCase)
            ? RunCommandTimeout
            : CommandTimeout;

        bool lockTaken = false;

        try
        {
            lockTaken = await _sendLock.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);

            if (!lockTaken)
            {
                EmitLog("[Xdebug] Таймаут ожидания отправки команды.");
                return;
            }

            using var commandCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _cts?.Token ?? CancellationToken.None);

            commandCts.CancelAfter(timeout);

            int transactionId = Interlocked.Increment(ref _transactionId);

            await WriteCommandAsync(stream, $"{command} -i {transactionId}", commandCts.Token)
                .ConfigureAwait(false);

            string responseXml = await ReadDbgpPacketAsync(stream, commandCts.Token)
                .ConfigureAwait(false);

            if (string.IsNullOrEmpty(responseXml))
            {
                EmitLog("[Xdebug] Пустой ответ от отладчика, завершение сессии.");
                EndSessionInternal(client);
                return;
            }

            XDocument doc;

            try
            {
                doc = XDocument.Parse(responseXml);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[Xdebug] Ошибка парсинга ответа");
                EmitLog($"[Xdebug] Некорректный XML-ответ: {ex.Message}");
                return;
            }

            string status = doc.Root?.Attribute("status")?.Value ?? string.Empty;

            if (status == "break")
            {
                IsSessionPaused = true;

                XElement? message = doc.Root?
                    .Elements()
                    .FirstOrDefault(element => element.Name.LocalName == "message");

                string file = message?.Attribute("filename")?.Value ?? string.Empty;
                int line = int.TryParse(message?.Attribute("lineno")?.Value, out int parsedLine)
                    ? parsedLine
                    : 1;

                SafeInvokeBreakHit(file, line);

                await FetchLocalVariablesAsync(stream, commandCts.Token).ConfigureAwait(false);
            }
            else if (status is "stopping" or "stopped")
            {
                EndSessionInternal(client);
            }
        }
        catch (OperationCanceledException)
        {
            EmitLog("[Xdebug] Таймаут или отмена команды отладки.");
            EndSessionInternal(client);
        }
        catch (IOException ex)
        {
            EmitLog($"[Xdebug] Соединение потеряно: {ex.Message}");
            EndSessionInternal(client);
        }
        catch (SocketException ex)
        {
            EmitLog($"[Xdebug] Ошибка сокета: {ex.Message}");
            EndSessionInternal(client);
        }
        catch (ObjectDisposedException)
        {
            EndSessionInternal(client);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[Xdebug] Критическая ошибка в SendStepCommand");
            EmitLog($"[Xdebug] Ошибка: {ex.Message}");
            EndSessionInternal(client);
        }
        finally
        {
            if (lockTaken)
                _sendLock.Release();
        }
    }

    private async Task FetchLocalVariablesAsync(NetworkStream stream, CancellationToken token)
    {
        try
        {
            int transactionId = Interlocked.Increment(ref _transactionId);

            await WriteCommandAsync(stream, $"context_get -i {transactionId} -d 0", token)
                .ConfigureAwait(false);

            string xml = await ReadDbgpPacketAsync(stream, token).ConfigureAwait(false);

            if (string.IsNullOrEmpty(xml))
                return;

            var variables = new List<DebugVariable>();

            try
            {
                XDocument doc = XDocument.Parse(xml);

                foreach (XElement property in doc.Descendants().Where(element => element.Name.LocalName == "property"))
                {
                    string name = property.Attribute("fullname")?.Value
                                  ?? property.Attribute("name")?.Value
                                  ?? string.Empty;

                    string type = property.Attribute("type")?.Value ?? "mixed";
                    string encoding = property.Attribute("encoding")?.Value ?? string.Empty;
                    string rawValue = property.Value;

                    if (encoding.Equals("base64", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(rawValue))
                    {
                        try
                        {
                            rawValue = Encoding.UTF8.GetString(Convert.FromBase64String(rawValue));
                        }
                        catch (FormatException)
                        {
                            // Оставляем исходное значение.
                        }
                    }

                    variables.Add(new DebugVariable(name, type, rawValue));
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[Xdebug] Ошибка парсинга переменных");
                EmitLog($"[Xdebug] Ошибка разбора переменных: {ex.Message}");
            }

            SafeInvokeVariablesUpdated(variables);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Xdebug] Ошибка при получении переменных");
            EmitLog($"[Xdebug] Ошибка получения переменных: {ex.Message}");
        }
    }

    private void EndSessionInternal(TcpClient? expectedClient = null, string? reason = null)
    {
        TcpClient? clientToClose;
        NetworkStream? streamToClose;

        lock (_stateLock)
        {
            if (expectedClient != null && !ReferenceEquals(_activeClient, expectedClient))
                return;

            if (_activeClient == null && _activeStream == null)
                return;

            clientToClose = _activeClient;
            streamToClose = _activeStream;

            _activeClient = null;
            _activeStream = null;
            IsSessionPaused = false;
        }

        try { streamToClose?.Close(); } catch { }
        try { clientToClose?.Close(); } catch { }
        try { streamToClose?.Dispose(); } catch { }
        try { clientToClose?.Dispose(); } catch { }

        EmitLog(string.IsNullOrWhiteSpace(reason)
            ? "[Xdebug] Выполнение скрипта завершено."
            : $"[Xdebug] Сессия завершена: {reason}.");

        try
        {
            SessionEnded?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Xdebug] Ошибка в обработчике SessionEnded");
        }
    }

    private void TryDisposeClientIfNotActive(TcpClient client)
    {
        try
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeClient, client))
                    return;
            }

            client.Dispose();
        }
        catch { }
    }

    private static async Task WriteCommandAsync(NetworkStream stream, string command, CancellationToken token)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(command + "\0");
        await stream.WriteAsync(bytes.AsMemory(), token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task<string> ReadDbgpPacketAsync(NetworkStream stream, CancellationToken token)
    {
        var lengthBytes = new List<byte>(10);
        var single = new byte[1];

        while (true)
        {
            int read = await stream.ReadAsync(single.AsMemory(), token).ConfigureAwait(false);

            if (read == 0)
                return string.Empty;

            if (single[0] == 0)
                break;

            if (single[0] < (byte)'0' || single[0] > (byte)'9')
                return string.Empty;

            lengthBytes.Add(single[0]);

            if (lengthBytes.Count > 10)
                return string.Empty;
        }

        if (!int.TryParse(Encoding.ASCII.GetString(lengthBytes.ToArray()), out int length) ||
            length <= 0 ||
            length > MaxPacketSize)
        {
            return string.Empty;
        }

        byte[] buffer = new byte[length];
        int totalRead = 0;

        while (totalRead < length)
        {
            int read = await stream
                .ReadAsync(buffer.AsMemory(totalRead, length - totalRead), token)
                .ConfigureAwait(false);

            if (read == 0)
                return string.Empty;

            totalRead += read;
        }

        int terminatorRead = await stream.ReadAsync(single.AsMemory(), token).ConfigureAwait(false);

        if (terminatorRead == 0 || single[0] != 0)
            return string.Empty;

        return Encoding.UTF8.GetString(buffer);
    }

    private void SafeInvokeBreakHit(string file, int line)
    {
        try
        {
            BreakHit?.Invoke(Uri.UnescapeDataString(file), line);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Xdebug] Ошибка в обработчике BreakHit");
        }
    }

    private void SafeInvokeVariablesUpdated(List<DebugVariable> variables)
    {
        try
        {
            VariablesUpdated?.Invoke(variables);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Xdebug] Ошибка в обработчике VariablesUpdated");
        }
    }

    private void EmitLog(string message)
    {
        try
        {
            Log.Information(message);
            DebugLog?.Invoke(message);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Xdebug] Ошибка при отправке лога");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        StopListening();

        _disposed = true;

        try { _sendLock.Dispose(); } catch { }

        GC.SuppressFinalize(this);
    }
}
