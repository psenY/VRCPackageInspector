using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using PsenY7.PackageInspector.Importer;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.ProjectDiff;

namespace PsenY7.PackageInspector.Tests
{
    public sealed class ProjectDiffAndImporterTests
    {
        [Test]
        public void ProjectDiffEngine_ClassifiesNew_Same_Overwrite_Moved_GuidConflict_AndMissingShader()
        {
            var summary = new PackageSummary { PackageName = "Outfit_v2.1.unitypackage" };
            summary.Entries.Add(new PackageArchiveEntry { Guid = "00000000000000000000000000000001", AssetPath = "Assets/New.png", SizeBytes = 10 });
            summary.Entries.Add(new PackageArchiveEntry { Guid = "00000000000000000000000000000002", AssetPath = "Assets/Same.png", SizeBytes = 20 });
            summary.Entries.Add(new PackageArchiveEntry { Guid = "00000000000000000000000000000003", AssetPath = "Assets/Over.png", SizeBytes = 99 });
            summary.Entries.Add(new PackageArchiveEntry { Guid = "00000000000000000000000000000004", AssetPath = "Assets/v2.0/Moved.mat", SizeBytes = 30 });
            summary.Entries.Add(new PackageArchiveEntry { Guid = "00000000000000000000000000000005", AssetPath = "Assets/Conflict.mat", SizeBytes = 40 });
            summary.Materials.Add(new MaterialAssetInfo { AssetPath = "Assets/Conflict.mat", ShaderGuid = "deadbeefdeadbeefdeadbeefdeadbeef" });

            var snapshot = new ProjectSnapshot();
            snapshot.AddAsset("00000000000000000000000000000002", "Assets/Same.png", 20);
            snapshot.AddAsset("00000000000000000000000000000003", "Assets/Over.png", 50);
            snapshot.AddAsset("00000000000000000000000000000004", "Assets/v1.0/Moved.mat", 30);
            snapshot.AddAsset("99999999999999999999999999999999", "Assets/Conflict.mat", 40);

            var diff = ProjectDiffEngine.ComputeDiff(summary, snapshot);
            Assert.AreEqual(1, diff.NewCount);
            Assert.AreEqual(1, diff.SameCount);
            Assert.AreEqual(1, diff.OverwriteCount);
            Assert.AreEqual(1, diff.MovedCount);
            Assert.AreEqual(1, diff.GuidConflictCount);
            Assert.AreEqual(1, diff.MissingShaders.Count);
            Assert.AreEqual("deadbeefdeadbeefdeadbeefdeadbeef", diff.MissingShaders[0].ShaderGuid);
        }

        [Test]
        public void SelectivePackageImporter_ImportsOnlyCheckedEntries_PreservesMetaGuid_AndBlocksTraversal()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "vrc_imp_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string pkgPath = Path.Combine(tempDir, "sample.unitypackage");
            string projectRoot = Path.Combine(tempDir, "Project");

            try
            {
                const string keepGuid = "1234567890abcdef1234567890abcdef";
                const string skipGuid = "fedcba0987654321fedcba0987654321";
                const string evilGuid = "abcdefabcdefabcdefabcdefabcdefab";

                var builder = new SyntheticTarBuilder();
                string keepMeta = $"fileFormatVersion: 2\nguid: {keepGuid}\n";
                builder.AddUnityPackageAsset(keepGuid, "Assets/Imported/Keep.txt", Encoding.UTF8.GetBytes("hello"), keepMeta);
                builder.AddUnityPackageAsset(skipGuid, "Assets/Imported/Skip.txt", Encoding.UTF8.GetBytes("skip"));
                builder.AddUnityPackageAsset(evilGuid, "../../Escape.cs", Encoding.UTF8.GetBytes("evil"));
                File.WriteAllBytes(pkgPath, builder.BuildGzipTarBytes());

                var report = SelectivePackageImporter.ImportSelectedToRoot(pkgPath, new[] { keepGuid, evilGuid }, projectRoot);

                Assert.AreEqual(1, report.ImportedFiles);
                Assert.AreEqual(1, report.WrittenMetaFiles);
                Assert.AreEqual(1, report.RejectedEntries);

                string expectedAsset = Path.Combine(projectRoot, "Assets", "Imported", "Keep.txt");
                string expectedMeta = expectedAsset + ".meta";
                string skippedAsset = Path.Combine(projectRoot, "Assets", "Imported", "Skip.txt");
                Assert.IsTrue(File.Exists(expectedAsset));
                Assert.IsTrue(File.Exists(expectedMeta));
                Assert.IsFalse(File.Exists(skippedAsset));
                StringAssert.Contains(keepGuid, File.ReadAllText(expectedMeta));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
