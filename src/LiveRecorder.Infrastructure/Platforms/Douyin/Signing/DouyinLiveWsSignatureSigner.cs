using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Platforms.Douyin.Signing;

public sealed class DouyinLiveWsSignatureSigner
{
    public const string WebcastSdkVersion = "1.0.15";

    private readonly ILogger<DouyinLiveWsSignatureSigner> _logger;
    private readonly string _signerScriptPath;

    public DouyinLiveWsSignatureSigner(ILogger<DouyinLiveWsSignatureSigner> logger)
    {
        _logger = logger;
        _signerScriptPath = Path.Combine(AppContext.BaseDirectory, "Platforms", "Douyin", "Signing", "sign-livews.js");
    }

    public async Task<string> SignAsync(string roomId, string userUniqueId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new ArgumentException("Room id cannot be empty.", nameof(roomId));
        }

        if (string.IsNullOrWhiteSpace(userUniqueId))
        {
            throw new ArgumentException("User unique id cannot be empty.", nameof(userUniqueId));
        }

        if (!File.Exists(_signerScriptPath))
        {
            throw new FileNotFoundException("Douyin live websocket signer script is missing.", _signerScriptPath);
        }

        var stub = CreateMsStub(roomId, userUniqueId);
        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(_signerScriptPath);
        startInfo.ArgumentList.Add(stub);

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.Start();

        var standardOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardErrorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        var standardOutput = (await standardOutputTask).Trim();
        var standardError = (await standardErrorTask).Trim();

        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(standardOutput))
        {
            _logger.LogWarning(
                "Douyin live websocket signing failed. ExitCode={ExitCode}; Error={Error}",
                process.ExitCode,
                standardError);
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(standardError)
                    ? $"Douyin live websocket signer exited with code {process.ExitCode}."
                    : $"Douyin live websocket signer failed: {standardError}");
        }

        return standardOutput;
    }

    private static string CreateMsStub(string roomId, string userUniqueId)
    {
        var stubSource =
            $"live_id=1,aid=6383,version_code=180800,webcast_sdk_version={WebcastSdkVersion},room_id={roomId},sub_room_id=,sub_channel_id=,did_rule=3,user_unique_id={userUniqueId},device_platform=web,device_type=,ac=,identity=audience";
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(stubSource));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
