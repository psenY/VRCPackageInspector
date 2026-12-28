using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.Security;

namespace PsenY7.PackageInspector.Archives
{
    /// <summary>
    /// Injection-proof wrapper for whitelisted external archive tools (7z.exe, 7za.exe, unrar.exe).
    /// - Strict executable whitelist (never cmd.exe, powershell.exe, or WinRAR.exe).
    /// - Proper Win32 argument quoting + rejection of control characters + "--" option terminator.
    /// - Async stdout/stderr draining to prevent pipe deadlocks.
    /// - Timeout and CancellationToken-triggered child process termination.
    /// </summary>
    public static class ExternalArchiveTool
    {
        private static readonly HashSet<string> AllowedExecutableNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "7z.exe",
                "7za.exe",
                "7zz.exe",
                "unrar.exe",
                "7z",
                "7za",
                "7zz",
                "unrar"
            };

        private static readonly string[] DefaultCandidatePaths =
        {
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe",
            @"C:\Program Files\WinRAR\UnRAR.exe",
            @"C:\Program Files (x86)\WinRAR\UnRAR.exe",
            "/usr/bin/7z",
            "/usr/local/bin/7z",
            "/opt/homebrew/bin/7z"
        };

        public static string FindWhitelistedExecutable(string userOverridePath = null)
        {
            if (!string.IsNullOrWhiteSpace(userOverridePath))
            {
                if (IsWhitelistedExecutable(userOverridePath) && File.Exists(userOverridePath))
                {
                    return Path.GetFullPath(userOverridePath);
                }
                return null;
            }

            foreach (string path in DefaultCandidatePaths)
            {
                if (File.Exists(path) && IsWhitelistedExecutable(path))
                {
                    return path;
                }
            }
            return null;
        }

        public static bool IsWhitelistedExecutable(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;
            try
            {
                string fileName = Path.GetFileName(fullPath);
                return AllowedExecutableNames.Contains(fileName);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Escapes a single command-line argument using standard Win32 CommandLineToArgvW rules.
        /// Rejects NUL, CR, and LF control characters outright.
        /// </summary>
        public static string QuoteArgument(string arg)
        {
            if (arg == null) return "\"\"";
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\0' || c == '\r' || c == '\n')
                {
                    throw new ArgumentException("Argument contains forbidden control character.", nameof(arg));
                }
            }

            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 && !arg.EndsWith("\\", StringComparison.Ordinal))
            {
                return arg;
            }

            var sb = new StringBuilder(arg.Length + 4);
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }
            if (backslashes > 0)
            {
                sb.Append('\\', backslashes * 2);
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string BuildArgumentString(IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            bool first = true;
            foreach (string arg in args)
            {
                if (!first) sb.Append(' ');
                first = false;
                sb.Append(QuoteArgument(arg));
            }
            return sb.ToString();
        }

        public static List<DiscoveredPackageItem> ListUnityPackages(
            string archivePath,
            string executablePath = null,
            int timeoutMs = 15000,
            CancellationToken ct = default)
        {
            var results = new List<DiscoveredPackageItem>();
            string exe = FindWhitelistedExecutable(executablePath);
            if (string.IsNullOrEmpty(exe))
            {
                return results;
            }

            string fullArchivePath = Path.GetFullPath(archivePath);
            if (!File.Exists(fullArchivePath)) return results;

            bool isUnrar = Path.GetFileName(exe).StartsWith("unrar", StringComparison.OrdinalIgnoreCase);
            string[] args = isUnrar
                ? new[] { "lb", "--", fullArchivePath }
                : new[] { "l", "-slt", "-sccUTF-8", "--", fullArchivePath };

            string stdout = RunCaptureStdout(exe, args, timeoutMs, ct);
            string ext = AssetClassifier.GetNormalizedExtension(fullArchivePath);
            PackageSourceType srcType = ext == ".7z" ? PackageSourceType.Inside7z :
                                        ext == ".zip" ? PackageSourceType.InsideZip : PackageSourceType.InsideRar;

            if (isUnrar)
            {
                using (var reader = new StringReader(stdout))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (!PathSecurityValidator.TryValidateRelativePath(line, out string safePath, out _)) continue;
                        if (safePath.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
                        {
                            results.Add(new DiscoveredPackageItem
                            {
                                PackageName = Path.GetFileName(safePath),
                                ContainerArchivePath = fullArchivePath,
                                InternalRelativePath = safePath,
                                SourceType = srcType
                            });
                        }
                    }
                }
            }
            else
            {
                // Parse structured `7z l -slt` output (handles spaces in filenames reliably!)
                string currentPath = null;
                long currentSize = 0;
                bool isDir = false;

                using (var reader = new StringReader(stdout))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0)
                        {
                            FlushSevenZipEntry(currentPath, currentSize, isDir, fullArchivePath, srcType, results);
                            currentPath = null;
                            currentSize = 0;
                            isDir = false;
                            continue;
                        }
                        if (line.StartsWith("Path = ", StringComparison.Ordinal))
                        {
                            currentPath = line.Substring(7);
                        }
                        else if (line.StartsWith("Size = ", StringComparison.Ordinal))
                        {
                            long.TryParse(line.Substring(7).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out currentSize);
                        }
                        else if (line.StartsWith("Folder = +", StringComparison.Ordinal))
                        {
                            isDir = true;
                        }
                    }
                    FlushSevenZipEntry(currentPath, currentSize, isDir, fullArchivePath, srcType, results);
                }
            }

            return results;
        }

        private static void FlushSevenZipEntry(
            string rawPath,
            long size,
            bool isDir,
            string archivePath,
            PackageSourceType srcType,
            List<DiscoveredPackageItem> results)
        {
            if (isDir || string.IsNullOrEmpty(rawPath)) return;
            if (!PathSecurityValidator.TryValidateRelativePath(rawPath, out string safePath, out _)) return;
            if (!safePath.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)) return;

            // Avoid matching the container archive path itself (7z outputs a header block with Path = <archivePath>)
            if (string.Equals(rawPath, archivePath, StringComparison.OrdinalIgnoreCase)) return;

            results.Add(new DiscoveredPackageItem
            {
                PackageName = Path.GetFileName(safePath),
                ContainerArchivePath = archivePath,
                InternalRelativePath = safePath,
                SourceType = srcType,
                EstimatedSizeBytes = size
            });
        }

        public static PackageSummary InspectViaStdoutPipe(
            DiscoveredPackageItem item,
            ArchiveLimits limits = null,
            string executablePath = null,
            int timeoutMs = 60000,
            IProgress<float> progress = null,
            CancellationToken ct = default)
        {
            limits = limits ?? ArchiveLimits.Default;
            string exe = FindWhitelistedExecutable(executablePath);
            if (string.IsNullOrEmpty(exe))
            {
                return new PackageSummary
                {
                    PackageName = item.PackageName,
                    SourcePath = item.ContainerArchivePath,
                    SourceType = item.SourceType,
                    ParseError = "No whitelisted archive extractor found (7z.exe, 7za.exe, or unrar.exe)."
                };
            }

            if (!PathSecurityValidator.TryValidateRelativePath(item.InternalRelativePath, out string safeInternal, out string reason))
            {
                return new PackageSummary
                {
                    PackageName = item.PackageName,
                    SourcePath = item.ContainerArchivePath,
                    SourceType = item.SourceType,
                    ParseError = $"Rejected unsafe archive-internal path: {reason}"
                };
            }

            string fullArchive = Path.GetFullPath(item.ContainerArchivePath);
            bool isUnrar = Path.GetFileName(exe).StartsWith("unrar", StringComparison.OrdinalIgnoreCase);
            string[] args = isUnrar
                ? new[] { "p", "-inul", "--", fullArchive, safeInternal }
                : new[] { "e", "-so", "--", fullArchive, safeInternal };

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = BuildArgumentString(args),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var stderrBuilder = new StringBuilder();
            using (var proc = new Process { StartInfo = psi })
            using (ct.Register(() => TryKillProcess(proc)))
            {
                proc.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data != null && stderrBuilder.Length < 4096)
                    {
                        stderrBuilder.AppendLine(e.Data);
                    }
                };

                if (!proc.Start())
                {
                    return new PackageSummary
                    {
                        PackageName = item.PackageName,
                        SourcePath = fullArchive,
                        SourceType = item.SourceType,
                        ParseError = "Failed to start archive extractor process."
                    };
                }

                proc.BeginErrorReadLine();

                var pkgReader = new UnityPackageReader(limits);
                PackageSummary summary;
                using (var bounded = new BoundedReadStream(proc.StandardOutput.BaseStream, limits.MaxEntrySizeBytes, leaveOpen: true, ct, safeInternal))
                {
                    summary = pkgReader.InspectStream(
                        bounded,
                        item.PackageName,
                        fullArchive,
                        item.SourceType,
                        item.EstimatedSizeBytes,
                        progress,
                        ct);
                }

                if (!proc.WaitForExit(timeoutMs))
                {
                    TryKillProcess(proc);
                    summary.Warnings.Add($"External extractor timed out after {timeoutMs} ms and was terminated.");
                }
                else
                {
                    // Ensure async ErrorDataReceived callbacks finish flushing before reading stderrBuilder
                    proc.WaitForExit();
                    if (proc.ExitCode != 0 && string.IsNullOrEmpty(summary.ParseError) && summary.Entries.Count == 0)
                    {
                        summary.ParseError = $"Extractor exited with code {proc.ExitCode}: {stderrBuilder.ToString().Trim()}";
                    }
                }

                return summary;
            }
        }

        private static string RunCaptureStdout(string exe, string[] args, int timeoutMs, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = BuildArgumentString(args),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            using (var proc = new Process { StartInfo = psi })
            using (ct.Register(() => TryKillProcess(proc)))
            {
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null && stderr.Length < 4096) stderr.AppendLine(e.Data); };

                if (!proc.Start())
                {
                    throw new InvalidOperationException("Failed to launch archive extractor.");
                }

                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                if (!proc.WaitForExit(timeoutMs))
                {
                    TryKillProcess(proc);
                    throw new TimeoutException($"Archive listing timed out after {timeoutMs} ms.");
                }
                // Wait briefly for async output handlers to flush
                proc.WaitForExit();
            }

            ct.ThrowIfCancellationRequested();
            return stdout.ToString();
        }

        private static void TryKillProcess(Process proc)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                }
            }
            catch
            {
                // Process may have exited concurrently.
            }
        }
    }
}
