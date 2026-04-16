using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace LiveRecorder.Infrastructure.Platforms.Douyin.Signing;

public sealed class DouyinXBogusSigner
{
    private readonly ILogger<DouyinXBogusSigner> _logger;
    private readonly string _signerScriptPath;

    public DouyinXBogusSigner(ILogger<DouyinXBogusSigner> logger)
    {
        _logger = logger;
        _signerScriptPath = Path.Combine(AppContext.BaseDirectory, "Platforms", "Douyin", "Signing", "sign-xbogus.js");
    }

    public async Task<string> SignAsync(string requestUrl, string userAgent, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(requestUrl))
        {
            throw new ArgumentException("Request URL cannot be empty.", nameof(requestUrl));
        }

        if (!File.Exists(_signerScriptPath))
        {
            throw new FileNotFoundException("Douyin X-Bogus signer script is missing.", _signerScriptPath);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(_signerScriptPath);
        startInfo.ArgumentList.Add(requestUrl);
        startInfo.ArgumentList.Add(userAgent ?? string.Empty);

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
                "Douyin X-Bogus signing failed. ExitCode={ExitCode}; Error={Error}",
                process.ExitCode,
                standardError);
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(standardError)
                    ? $"Douyin X-Bogus signer exited with code {process.ExitCode}."
                    : $"Douyin X-Bogus signer failed: {standardError}");
        }

        return standardOutput;
    }
}
