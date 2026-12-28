using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using NUnit.Framework;
using PsenY7.PackageInspector.Archives;
using PsenY7.PackageInspector.Security;

namespace PsenY7.PackageInspector.Tests
{
    public sealed class SecurityAndBoundsTests
    {
        [TestCase("../../evil.cs")]
        [TestCase("Assets/../../evil.cs")]
        [TestCase("/etc/passwd")]
        [TestCase(@"C:\Windows\System32\evil.dll")]
        [TestCase(@"\\server\share\evil.cs")]
        [TestCase("Assets/CON.cs")]
        [TestCase("Assets/NUL.txt")]
        [TestCase("Assets/bad?.prefab")]
        [TestCase("Assets/traildot.")]
        [TestCase("Assets/bad\0name.cs")]
        public void PathSecurityValidator_RejectsTraversalAndDangerousPaths(string badPath)
        {
            Assert.IsFalse(PathSecurityValidator.TryValidateRelativePath(badPath, out _, out string reason),
                $"Expected rejection for: {badPath}");
            Assert.IsNotEmpty(reason);
        }

        [Test]
        public void UnityPackageReader_RejectsZipSlip_AbsolutePath_AndSymlink()
        {
            var builder = new SyntheticTarBuilder();
            builder.AddUnityPackageAsset("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "../../evil.cs", Encoding.UTF8.GetBytes("bad"));
            builder.AddUnityPackageAsset("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", @"C:\Windows\evil.cs", Encoding.UTF8.GetBytes("bad"));
            builder.AddFile("cccccccccccccccccccccccccccccccc/asset", Array.Empty<byte>(), '2', "/etc/passwd");
            builder.AddUnityPackageAsset("dddddddddddddddddddddddddddddddd", "Assets/Safe/ok.txt", Encoding.UTF8.GetBytes("ok"));

            byte[] gz = builder.BuildGzipTarBytes();
            using (var ms = new MemoryStream(gz))
            {
                var summary = new UnityPackageReader().InspectStream(ms, "sec.unitypackage", "", Models.PackageSourceType.Direct, gz.Length);
                Assert.AreEqual(1, summary.Entries.Count);
                Assert.AreEqual("Assets/Safe/ok.txt", summary.Entries[0].AssetPath);
                Assert.GreaterOrEqual(summary.SecurityRejections.Count, 3);
            }
        }

        [Test]
        public void UnityPackageReader_EnforcesMaxEntrySize_AndArchiveBombGuard()
        {
            var builder = new SyntheticTarBuilder();
            // 2 MB of zeros compresses drastically (< 10 KB)
            byte[] zeros = new byte[2 * 1024 * 1024];
            builder.AddUnityPackageAsset("eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee", "Assets/bomb.bin", zeros);
            byte[] gz = builder.BuildGzipTarBytes();

            var strictLimits = new ArchiveLimits
            {
                MaxEntrySizeBytes = 512 * 1024
            };

            Assert.Throws<InvalidDataExceptionWithEntry>(() =>
            {
                using (var ms = new MemoryStream(gz))
                {
                    new UnityPackageReader(strictLimits).InspectStream(ms, "bomb.unitypackage", "", Models.PackageSourceType.Direct, gz.Length);
                }
            });

            var ratioLimits = new ArchiveLimits
            {
                MaxEntrySizeBytes = 10 * 1024 * 1024,
                BombRatioThresholdBytes = 100 * 1024,
                MaxCompressionRatio = 10.0
            };

            Assert.Throws<InvalidDataExceptionWithEntry>(() =>
            {
                using (var ms = new MemoryStream(gz))
                {
                    new UnityPackageReader(ratioLimits).InspectStream(ms, "bomb.unitypackage", "", Models.PackageSourceType.Direct, gz.Length);
                }
            });
        }

        [Test]
        public void ZipArchiveReader_RejectsZipSlipEntries()
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var evil = zip.CreateEntry("../../evil.cs");
                    using (var s = evil.Open()) s.WriteByte(1);
                    var good = zip.CreateEntry("Assets/good.txt");
                    using (var s = good.Open()) s.WriteByte(2);
                }
                ms.Position = 0;

                var sum = new ZipArchiveReader().InspectZipStream(ms, "t.zip", "mem", ms.Length);
                Assert.AreEqual(1, sum.Entries.Count);
                Assert.AreEqual("Assets/good.txt", sum.Entries[0].AssetPath);
                Assert.AreEqual(1, sum.SecurityRejections.Count);
            }
        }

        [Test]
        public void ExternalArchiveTool_WhitelistAndEscaping_BlockInjection()
        {
            Assert.IsFalse(ExternalArchiveTool.IsWhitelistedExecutable(@"C:\Windows\System32\cmd.exe"));
            Assert.IsFalse(ExternalArchiveTool.IsWhitelistedExecutable(@"C:\Windows\System32\powershell.exe"));
            Assert.IsFalse(ExternalArchiveTool.IsWhitelistedExecutable(@"C:\Program Files\WinRAR\WinRAR.exe"));
            Assert.IsTrue(ExternalArchiveTool.IsWhitelistedExecutable(@"C:\Program Files\7-Zip\7z.exe"));
            Assert.IsTrue(ExternalArchiveTool.IsWhitelistedExecutable(@"C:\Program Files\WinRAR\UnRAR.exe"));

            string quoted = ExternalArchiveTool.QuoteArgument(@"dir\file ""name""\");
            Assert.AreEqual("\"dir\\file \\\"name\\\"\\\\\"", quoted);
            Assert.Throws<ArgumentException>(() => ExternalArchiveTool.QuoteArgument("bad\narg"));
        }
    }
}
