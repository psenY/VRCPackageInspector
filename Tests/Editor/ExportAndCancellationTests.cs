using System;
using System.IO;
using System.Text;
using System.Threading;
using NUnit.Framework;
using PsenY7.PackageInspector.Archives;
using PsenY7.PackageInspector.Export;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Tests
{
    public sealed class ExportAndCancellationTests
    {
        [Test]
        public void CancellationToken_CancelsEarlyDuringInspection()
        {
            var builder = new SyntheticTarBuilder();
            for (int i = 0; i < 20; i++)
            {
                string guid = i.ToString("x32");
                builder.AddUnityPackageAsset(guid, $"Assets/Item_{i}.txt", Encoding.UTF8.GetBytes("payload"));
            }
            byte[] gz = builder.BuildGzipTarBytes();

            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                Assert.Throws<OperationCanceledException>(() =>
                {
                    using (var ms = new MemoryStream(gz))
                    {
                        new UnityPackageReader().InspectStream(ms, "cancel.unitypackage", "", PackageSourceType.Direct, gz.Length, null, cts.Token);
                    }
                });
            }
        }

        [Test]
        public void ReportExporter_ProducesValidJsonAndMarkdown_WithoutUtf8Bom()
        {
            var sum = new PackageSummary
            {
                PackageName = "MyOutfit\"v2.unitypackage",
                SourcePath = @"C:\Packages\MyOutfit.unitypackage",
                SourceType = PackageSourceType.Direct,
                TotalPackageBytes = 1024 * 1024
            };
            sum.Entries.Add(new PackageArchiveEntry
            {
                Guid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                AssetPath = "Assets/Outfit.prefab",
                Category = AssetCategory.Prefab,
                SizeBytes = 2048
            });
            sum.PrefabStats.Add(new YamlComponentSummary
            {
                Name = "Outfit",
                Path = "Assets/Outfit.prefab",
                PhysBoneCount = 3,
                VrcFuryCount = 1,
                ModularAvatarCount = 2
            });
            sum.AggregateMetrics();

            string json = ReportExporter.ToJson(sum);
            StringAssert.Contains("\"packageName\": \"MyOutfit\\\"v2.unitypackage\"", json);
            StringAssert.Contains("\"physBones\": 3", json);
            StringAssert.Contains("\"vrcFuryComponents\": 1", json);

            string md = ReportExporter.ToMarkdown(sum);
            StringAssert.Contains("# Package Inspection Report:", md);
            StringAssert.Contains("| VRC PhysBone | 3 |", md);

            string tempFile = Path.Combine(Path.GetTempPath(), "vrc_report_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ReportExporter.SaveJson(sum, tempFile);
                byte[] bytes = File.ReadAllBytes(tempFile);
                Assert.IsFalse(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                    "Exported JSON must not have UTF-8 BOM.");
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }
    }
}
