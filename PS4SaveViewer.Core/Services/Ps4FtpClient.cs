using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PS4SaveViewer.Core.Services;

public sealed record FtpEntry(
    string Name,
    bool IsDirectory,
    long SizeBytes,
    DateTime ModifiedUtc);

public sealed partial class Ps4FtpClient : IDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly TimeSpan _timeout;
    private TcpClient? _controlClient;
    private NetworkStream? _controlStream;
    private StreamReader? _reader;
    private StreamWriter? _writer;

    public Ps4FtpClient(string host, int port = 2121, TimeSpan? timeout = null)
    {
        _host = host.Trim();
        _port = port;
        _timeout = timeout ?? TimeSpan.FromSeconds(6);
    }

    public async Task ConnectAsync(
        string username = "anonymous",
        string password = "",
        CancellationToken ct = default)
    {
        _controlClient = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        await _controlClient.ConnectAsync(_host, _port, cts.Token);
        _controlClient.ReceiveTimeout = (int)_timeout.TotalMilliseconds;
        _controlClient.SendTimeout = (int)_timeout.TotalMilliseconds;

        _controlStream = _controlClient.GetStream();
        _reader = new StreamReader(_controlStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        _writer = new StreamWriter(_controlStream, new UTF8Encoding(false), leaveOpen: true)
        {
            NewLine = "\r\n",
            AutoFlush = true
        };

        var welcome = await ReadResponseAsync(cts.Token);
        if (welcome.Code is < 200 or >= 400)
            throw new IOException($"FTP server rejected connection: {welcome.Code} {welcome.Message}");

        var userResp = await SendCommandAsync($"USER {username}", cts.Token);
        if (userResp.Code == 331)
        {
            var passResp = await SendCommandAsync($"PASS {password}", cts.Token);
            if (passResp.Code is < 200 or >= 400)
                throw new IOException($"FTP login failed: {passResp.Code} {passResp.Message}");
        }
        else if (userResp.Code is < 200 or >= 400)
        {
            throw new IOException($"FTP USER failed: {userResp.Code} {userResp.Message}");
        }

        await SendCommandAsync("TYPE I", cts.Token);
    }

    public async Task<List<FtpEntry>> ListDirectoryAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        using var dataClient = await OpenPassiveDataChannelAsync(cts.Token);
        var listResp = await SendCommandAsync($"LIST {remotePath}", cts.Token);
        if (listResp.Code is >= 400)
            return new List<FtpEntry>();

        var lines = new List<string>();
        using (var dataStream = dataClient.GetStream())
        using (var dataReader = new StreamReader(dataStream, Encoding.UTF8))
        {
            while (true)
            {
                string? line = await dataReader.ReadLineAsync(cts.Token);
                if (line is null) break;
                if (!string.IsNullOrWhiteSpace(line))
                    lines.Add(line);
            }
        }

        // Read final transfer-complete response (226)
        await ReadResponseAsync(cts.Token);

        var entries = new List<FtpEntry>();
        foreach (string line in lines)
        {
            var parsed = ParseUnixListLine(line);
            if (parsed is not null && parsed.Name is not "." and not "..")
                entries.Add(parsed);
        }
        return entries;
    }

    public async Task<byte[]?> DownloadBytesAsync(string remotePath, int maxBytes = 2 * 1024 * 1024, CancellationToken ct = default)
    {
        EnsureConnected();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        using var dataClient = await OpenPassiveDataChannelAsync(cts.Token);
        var retrResp = await SendCommandAsync($"RETR {remotePath}", cts.Token);
        if (retrResp.Code is >= 400)
            return null;

        using var ms = new MemoryStream();
        using (var dataStream = dataClient.GetStream())
        {
            byte[] buffer = new byte[8192];
            while (ms.Length < maxBytes)
            {
                int toRead = (int)Math.Min(buffer.Length, maxBytes - ms.Length);
                int read = await dataStream.ReadAsync(buffer.AsMemory(0, toRead), cts.Token);
                if (read == 0) break;
                ms.Write(buffer, 0, read);
            }
        }

        await ReadResponseAsync(cts.Token);
        return ms.ToArray();
    }

    public async Task DownloadToFileAsync(string remotePath, string localPath, CancellationToken ct = default)
    {
        EnsureConnected();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(5));

        string? dir = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var dataClient = await OpenPassiveDataChannelAsync(cts.Token);
        var retrResp = await SendCommandAsync($"RETR {remotePath}", cts.Token);
        if (retrResp.Code is >= 400)
            throw new IOException($"FTP RETR failed for '{remotePath}': {retrResp.Code} {retrResp.Message}");

        await using (var dataStream = dataClient.GetStream())
        await using (var fs = File.Create(localPath))
        {
            await dataStream.CopyToAsync(fs, 65536, cts.Token);
        }

        await ReadResponseAsync(cts.Token);
    }

    public async Task UploadBytesAsync(string remotePath, byte[] data, CancellationToken ct = default)
    {
        using var ms = new MemoryStream(data);
        await UploadStreamAsync(ms, remotePath, ct);
    }

    public async Task UploadFileAsync(string localPath, string remotePath, CancellationToken ct = default)
    {
        await using var fs = File.OpenRead(localPath);
        await UploadStreamAsync(fs, remotePath, ct);
    }

    private async Task UploadStreamAsync(Stream source, string remotePath, CancellationToken ct)
    {
        EnsureConnected();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(5));

        using var dataClient = await OpenPassiveDataChannelAsync(cts.Token);
        var storResp = await SendCommandAsync($"STOR {remotePath}", cts.Token);
        if (storResp.Code is >= 400)
            throw new IOException($"FTP STOR failed for '{remotePath}': {storResp.Code} {storResp.Message}");

        using (var dataStream = dataClient.GetStream())
        {
            await source.CopyToAsync(dataStream, 65536, cts.Token);
            await dataStream.FlushAsync(cts.Token);
        }

        var doneResp = await ReadResponseAsync(cts.Token);
        if (doneResp.Code is >= 400)
            throw new IOException($"FTP upload did not complete for '{remotePath}': {doneResp.Code} {doneResp.Message}");
    }

    public async Task<bool> DirectoryExistsAsync(string remoteDir, CancellationToken ct = default)
    {
        EnsureConnected();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        string normalized = NormalizeRemotePath(remoteDir);
        var cwdResp = await SendCommandAsync($"CWD {normalized}", cts.Token);
        if (cwdResp.Code is >= 200 and < 300)
        {
            await SendCommandAsync("CWD /", cts.Token);
            return true;
        }
        return false;
    }

    public async Task EnsureDirectoryExistsAsync(string remoteDir, CancellationToken ct = default)
    {
        EnsureConnected();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        string normalized = NormalizeRemotePath(remoteDir);
        if (normalized == "/") return;

        string current = string.Empty;
        foreach (string part in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current += "/" + part;
            var cwdResp = await SendCommandAsync($"CWD {current}", cts.Token);
            if (cwdResp.Code is >= 200 and < 300)
                continue;

            var mkdResp = await SendCommandAsync($"MKD {current}", cts.Token);
            if (mkdResp.Code >= 400)
            {
                var verifyResp = await SendCommandAsync($"CWD {current}", cts.Token);
                if (verifyResp.Code >= 400)
                    throw new IOException($"Failed to create remote directory '{current}': {mkdResp.Code} {mkdResp.Message}");
            }
        }
        await SendCommandAsync("CWD /", cts.Token);
    }

    public async Task DeleteFileAsync(string remotePath, CancellationToken ct = default)
    {
        EnsureConnected();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        string normalized = NormalizeRemotePath(remotePath);
        var delResp = await SendCommandAsync($"DELE {normalized}", cts.Token);
        if (delResp.Code >= 400)
            throw new IOException($"Failed to delete remote file '{normalized}': {delResp.Code} {delResp.Message}");
    }

    public async Task DeleteDirectoryRecursiveAsync(string remoteDir, CancellationToken ct = default)
    {
        EnsureConnected();
        string normalized = NormalizeRemotePath(remoteDir);
        if (normalized == "/") throw new ArgumentException("Refusing to delete root directory.");

        var entries = await ListDirectoryAsync(normalized, ct);
        foreach (var entry in entries)
        {
            string childPath = $"{normalized}/{entry.Name}";
            if (entry.IsDirectory)
            {
                await DeleteDirectoryRecursiveAsync(childPath, ct);
            }
            else
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(_timeout);
                var delResp = await SendCommandAsync($"DELE {childPath}", cts.Token);
                if (delResp.Code >= 400)
                    throw new IOException($"Failed to delete remote file '{childPath}': {delResp.Code} {delResp.Message}");
            }
        }

        using var rmdCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        rmdCts.CancelAfter(_timeout);
        await SendCommandAsync("CWD /", rmdCts.Token);
        var rmdResp = await SendCommandAsync($"RMD {normalized}", rmdCts.Token);
        if (rmdResp.Code >= 400)
            throw new IOException($"Failed to remove remote directory '{normalized}': {rmdResp.Code} {rmdResp.Message}");
    }

    private static string NormalizeRemotePath(string path)
    {
        string p = path.Replace('\\', '/').Trim();
        if (!p.StartsWith('/')) p = "/" + p;
        return p.Length > 1 ? p.TrimEnd('/') : p;
    }

    private async Task<TcpClient> OpenPassiveDataChannelAsync(CancellationToken ct)
    {
        var pasvResp = await SendCommandAsync("PASV", ct);
        if (pasvResp.Code != 227)
            throw new IOException($"PASV failed: {pasvResp.Code} {pasvResp.Message}");

        var (ip, port) = ParsePasvEndpoint(pasvResp.Message, _host);
        var dataClient = new TcpClient();
        await dataClient.ConnectAsync(ip, port, ct);
        dataClient.ReceiveTimeout = (int)_timeout.TotalMilliseconds;
        dataClient.SendTimeout = (int)_timeout.TotalMilliseconds;
        return dataClient;
    }

    private async Task<(int Code, string Message)> SendCommandAsync(string cmd, CancellationToken ct)
    {
        await _writer!.WriteLineAsync(cmd.AsMemory(), ct);
        return await ReadResponseAsync(ct);
    }

    private async Task<(int Code, string Message)> ReadResponseAsync(CancellationToken ct)
    {
        string? firstLine = await _reader!.ReadLineAsync(ct)
            ?? throw new IOException("FTP connection closed unexpectedly.");

        if (firstLine.Length < 3 || !int.TryParse(firstLine.AsSpan(0, 3), out int code))
            return (0, firstLine);

        if (firstLine.Length >= 4 && firstLine[3] == '-')
        {
            var sb = new StringBuilder(firstLine);
            string endPrefix = $"{code:D3} ";
            while (true)
            {
                string? next = await _reader.ReadLineAsync(ct);
                if (next is null) break;
                sb.AppendLine().Append(next);
                if (next.StartsWith(endPrefix, StringComparison.Ordinal))
                    break;
            }
            return (code, sb.ToString());
        }

        return (code, firstLine.Length > 4 ? firstLine[4..] : string.Empty);
    }

    public static (string Host, int Port) ParsePasvEndpoint(string message, string fallbackHost)
    {
        var match = PasvRegex().Match(message);
        if (!match.Success)
            throw new FormatException($"Could not parse PASV response: '{message}'");

        int h1 = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        int h2 = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        int h3 = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        int h4 = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
        int p1 = int.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture);
        int p2 = int.Parse(match.Groups[6].Value, CultureInfo.InvariantCulture);

        string ip = (h1 == 0 && h2 == 0 && h3 == 0 && h4 == 0)
            ? fallbackHost
            : $"{h1}.{h2}.{h3}.{h4}";

        int port = (p1 << 8) | p2;
        return (ip, port);
    }

    public static FtpEntry? ParseUnixListLine(string line)
    {
        // Standard Unix FTP LIST: drwxr-xr-x 1 root wheel 4096 Dec 22 20:15 CUSA07408
        var match = UnixListRegex().Match(line);
        if (!match.Success)
            return null;

        string perms = match.Groups["perms"].Value;
        bool isDir = perms.StartsWith('d');
        long size = long.TryParse(match.Groups["size"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long s) ? s : 0;
        string month = match.Groups["month"].Value;
        string day = match.Groups["day"].Value;
        string timeOrYear = match.Groups["timeOrYear"].Value;
        string name = match.Groups["name"].Value.TrimEnd('\r', '\n');

        DateTime modifiedUtc = ParseFtpDate(month, day, timeOrYear);
        return new FtpEntry(name, isDir, size, modifiedUtc);
    }

    private static DateTime ParseFtpDate(string month, string day, string timeOrYear)
    {
        string[] formats = timeOrYear.Contains(':')
            ? new[] { "MMM d HH:mm yyyy", "MMM dd HH:mm yyyy" }
            : new[] { "MMM d yyyy", "MMM dd yyyy" };

        string candidate = timeOrYear.Contains(':')
            ? $"{month} {day} {timeOrYear} {DateTime.UtcNow.Year}"
            : $"{month} {day} {timeOrYear}";

        if (DateTime.TryParseExact(
            candidate,
            formats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dt))
        {
            return dt;
        }
        return DateTime.MinValue;
    }

    private void EnsureConnected()
    {
        if (_controlClient is null || !_controlClient.Connected || _writer is null || _reader is null)
            throw new InvalidOperationException("FTP client is not connected.");
    }

    [GeneratedRegex(@"\((\d+),(\d+),(\d+),(\d+),(\d+),(\d+)\)")]
    private static partial Regex PasvRegex();

    [GeneratedRegex(@"^(?<perms>[drwx\-lspcbStT]{10})\s+\d+\s+\S+\s+\S+\s+(?<size>\d+)\s+(?<month>[A-Za-z]{3})\s+(?<day>\d{1,2})\s+(?<timeOrYear>\d{2}:\d{2}|\d{4})\s+(?<name>.+)$")]
    private static partial Regex UnixListRegex();

    public void Dispose()
    {
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _controlStream?.Dispose(); } catch { }
        try { _controlClient?.Dispose(); } catch { }
    }
}
