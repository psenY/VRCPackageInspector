using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using PsenY7.PackageInspector.Archives;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Tests
{
    public sealed class TarAndUnityPackageTests
    {
        [Test]
        public void TarReader_SupportsUstarPrefix_GnuLongName_PaxCjkUtf8_AndBase256()
        {
            var builder = new SyntheticTarBuilder();
            string ustarLong = "Assets/VeryLongFolder/SubFolder/Model.prefab";
            builder.AddFile("Model.prefab", Encoding.UTF8.GetBytes("ustar"), '0', "", "Assets/VeryLongFolder/SubFolder");

            string gnuLong = "Assets/" + new string('a', 110) + "/LongAsset.mat";
            builder.AddGnuLongNameFile(gnuLong, Encoding.UTF8.GetBytes("gnu"));

            string cjkPath = "Assets/衣装テスト/マヌカ_かわいい服/ドレス.prefab";
            builder.AddPaxFile(cjkPath, Encoding.UTF8.GetBytes("pax"));

            builder.AddBase256SizeFile("Assets/base256.bin", new byte[1234]);

            var entries = new System.Collections.Generic.List<string>();
            using (var ms = new MemoryStream(builder.BuildTarBytes()))
            using (var tar = new TarStreamReader(ms))
            {
                TarEntryHeader h;
                while ((h = tar.GetNextEntry()) != null)
                {
                    entries.Add(h.Name);
                    if (h.Name == "Assets/base256.bin")
                    {
                        Assert.AreEqual(1234, h.Size);
                    }
                }
            }

            Assert.Contains(ustarLong, entries);
            Assert.Contains(gnuLong, entries);
            Assert.Contains(cjkPath, entries);
            Assert.Contains("Assets/base256.bin", entries);
        }

        [Test]
        public void UnityPackageReader_ParsesLongPaths_CjkPax_Meta_Preview_AndVrcYaml()
        {
            const string prefabGuid = "11111111111111111111111111111111";
            const string texGuid = "22222222222222222222222222222222";
            const string matGuid = "33333333333333333333333333333333";

            string prefabYaml =
                "%YAML 1.1\n" +
                "--- !u!1 &1\nGameObject:\n  m_Name: TestAvatar\n" +
                "--- !u!4 &2\nTransform:\n" +
                "--- !u!137 &3\nSkinnedMeshRenderer:\n" +
                "--- !u!114 &4\nMonoBehaviour:\n  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5, type: 3}\n  pull: 0.2\n  spring: 0.4\n  multiChildType: 0\n" +
                "--- !u!114 &5\nMonoBehaviour:\n  m_Script: {fileID: -1631200402, guid: 2a2c05204084d904aa4945ccff20d8e5, type: 3}\n  shapeType: 0\n  insideBounds: 0\n" +
                "--- !u!114 &6\nMonoBehaviour:\n  m_Script: {fileID: 11500000, guid: d9e94e501a2d4c95bff3d5601013d923, type: 3}\n  type: VF.Model.Feature.Toggle\n" +
                "--- !u!114 &7\nMonoBehaviour:\n  m_Script: {fileID: 11500000, guid: 2df373bf91cf30b4bbd495e11cb1a2ec, type: 3}\n";

            string matYaml =
                "%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Name: DressMat\n  m_Shader: {fileID: 4800000, guid: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, type: 3}\n  m_TexEnvs:\n    - _MainTex:\n        m_Texture: {fileID: 2800000, guid: 22222222222222222222222222222222, type: 3}\n";

            string longAssetPath = "Assets/Outfits/" + new string('x', 95) + "/衣装.prefab";
            byte[] png = SyntheticTarBuilder.BuildPngHeaderBytes(2048, 2048, 8, 6);

            var builder = new SyntheticTarBuilder();
            builder.AddPaxFile($"{prefabGuid}/pathname", Encoding.UTF8.GetBytes("\uFEFF" + longAssetPath + "\n00"));
            builder.AddFile($"./{prefabGuid}/asset", Encoding.UTF8.GetBytes(prefabYaml));
            builder.AddUtf8File($"{prefabGuid}/asset.meta", $"fileFormatVersion: 2\nguid: {prefabGuid}\n");
            builder.AddFile($"{prefabGuid}/preview.png", png);

            builder.AddUnityPackageAsset(texGuid, "Assets/Textures/main.png", png,
                $"fileFormatVersion: 2\nguid: {texGuid}\nTextureImporter:\n  maxTextureSize: 1024\n  enableMipMap: 1\n  textureCompression: 1\n");
            builder.AddUnityPackageAsset(matGuid, "Assets/Materials/dress.mat", Encoding.UTF8.GetBytes(matYaml));

            byte[] gzBytes = builder.BuildGzipTarBytes();
            var reader = new UnityPackageReader();
            PackageSummary sum;
            using (var ms = new MemoryStream(gzBytes))
            {
                sum = reader.InspectStream(ms, "test.unitypackage", "mem://test.unitypackage", PackageSourceType.Direct, gzBytes.Length);
            }

            Assert.IsNull(sum.ParseError);
            Assert.AreEqual(3, sum.Entries.Count);
            Assert.AreEqual(1, sum.TotalPhysBones);
            Assert.AreEqual(1, sum.TotalPhysBoneColliders);
            Assert.AreEqual(1, sum.TotalVrcFuryComponents);
            Assert.AreEqual(1, sum.TotalModularAvatarComponents);
            Assert.AreEqual(1, sum.TotalSkinnedMeshes);
            Assert.AreEqual(1, sum.TextureCount);
            Assert.AreEqual(1, sum.Materials.Count);
            Assert.IsTrue(sum.AllReferencedShaderGuids.Contains("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"));

            var prefabEntry = sum.Entries.First(e => e.Guid == prefabGuid);
            Assert.AreEqual(longAssetPath, prefabEntry.AssetPath);
            Assert.IsTrue(prefabEntry.HasMeta);
            Assert.IsTrue(prefabEntry.HasPreview);

            var texEntry = sum.Entries.First(e => e.Guid == texGuid);
            Assert.IsNotNull(texEntry.TextureInfo);
            Assert.AreEqual(2048, texEntry.TextureInfo.Width);
            Assert.AreEqual(1024, texEntry.TextureInfo.EffectiveWidth);
        }

        [Test]
        public void ZipArchiveReader_InspectsZipWithTextureAndNestedUnityPackage()
        {
            string tempZip = Path.Combine(Path.GetTempPath(), "vrc_pkg_test_" + System.Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                byte[] png = SyntheticTarBuilder.BuildPngHeaderBytes(512, 512);
                var pkgBuilder = new SyntheticTarBuilder();
                pkgBuilder.AddUnityPackageAsset("44444444444444444444444444444444", "Assets/Tex/a.png", png);
                byte[] nestedPkg = pkgBuilder.BuildGzipTarBytes();

                using (var fs = File.Create(tempZip))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    var e1 = zip.CreateEntry("textures/icon.png");
                    using (var s = e1.Open()) s.Write(png, 0, png.Length);

                    var e2 = zip.CreateEntry("inner/outfit.unitypackage");
                    using (var s = e2.Open()) s.Write(nestedPkg, 0, nestedPkg.Length);
                }

                var zipReader = new ZipArchiveReader();
                var summary = zipReader.InspectZipArchive(tempZip);
                Assert.AreEqual(2, summary.Entries.Count);
                Assert.AreEqual(1, summary.TextureCount);

                var nestedSummary = zipReader.InspectNestedUnityPackage(tempZip, "inner/outfit.unitypackage");
                Assert.IsNull(nestedSummary.ParseError);
                Assert.AreEqual(1, nestedSummary.Entries.Count);
            }
            finally
            {
                if (File.Exists(tempZip)) File.Delete(tempZip);
            }
        }
    }
}
