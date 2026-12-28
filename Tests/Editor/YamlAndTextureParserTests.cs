using System.IO;
using System.Text;
using NUnit.Framework;
using PsenY7.PackageInspector.Models;
using PsenY7.PackageInspector.Parsers;

namespace PsenY7.PackageInspector.Tests
{
    public sealed class YamlAndTextureParserTests
    {
        [Test]
        public void UnityYamlAnalyzer_DoesNotOvercountDynamicBoneOrPhysBone()
        {
            string yaml =
                "%YAML 1.1\n" +
                "--- !u!114 &1\nMonoBehaviour:\n  m_Damping: 0.1\n  m_Elasticity: 0.2\n  m_Stiffness: 0.3\n  m_Inert: 0.4\n" +
                "--- !u!114 &2\nMonoBehaviour:\n  m_Direction: 1\n  m_Center: {x: 0, y: 0, z: 0}\n  m_Bound: 0\n" +
                "--- !u!114 &3\nMonoBehaviour:\n  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5, type: 3}\n  pull: 0.2\n  spring: 0.5\n  multiChildType: 0\n  isAnimated: 0\n";

            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(yaml)))
            {
                var stat = UnityYamlAnalyzer.AnalyzeStream(ms, "Assets/Test.prefab");
                Assert.AreEqual(1, stat.DynamicBoneCount, "DynamicBone must be counted once per document, not 4x!");
                Assert.AreEqual(1, stat.DynamicBoneColliderCount, "DynamicBoneCollider must work regardless of field order!");
                Assert.AreEqual(1, stat.PhysBoneCount, "VRCPhysBone must be counted once per document!");
            }
        }

        [Test]
        public void TextureHeaderParser_ParsesPng_Tga_Psd_Dds_AndVramMath()
        {
            var meta = new TextureImportSettings { HasSettings = true, MaxTextureSize = 2048, EnableMipMap = true, TextureCompression = 1 };

            using (var ms = new MemoryStream(SyntheticTarBuilder.BuildPngHeaderBytes(4096, 4096, 8, 6)))
            {
                Assert.IsTrue(TextureHeaderParser.TryParseHeader(ms, ".png", meta, out var info));
                Assert.AreEqual(4096, info.Width);
                Assert.AreEqual(2048, info.EffectiveWidth);
                // 4096*4096*4 * 4/3 ≈ 89,478,485 bytes (~85.3 MB)
                Assert.That(info.EstimatedRgba32Bytes, Is.InRange(89_400_000L, 89_550_000L));
                // 4096*4096*1 * 4/3 ≈ 22,369,621 bytes (~21.3 MB)
                Assert.That(info.EstimatedCompressedBytes, Is.InRange(22_300_000L, 22_400_000L));
            }

            using (var ms = new MemoryStream(SyntheticTarBuilder.BuildTgaHeaderBytes(1024, 512, 32)))
            {
                Assert.IsTrue(TextureHeaderParser.TryParseHeader(ms, ".tga", null, out var info));
                Assert.AreEqual("TGA", info.Format);
                Assert.AreEqual(1024, info.Width);
                Assert.AreEqual(512, info.Height);
                Assert.IsTrue(info.HasAlpha);
            }

            using (var ms = new MemoryStream(SyntheticTarBuilder.BuildPsdHeaderBytes(2048, 1024, 4, 8)))
            {
                Assert.IsTrue(TextureHeaderParser.TryParseHeader(ms, ".psd", null, out var info));
                Assert.AreEqual("PSD", info.Format);
                Assert.AreEqual(2048, info.Width);
                Assert.AreEqual(1024, info.Height);
            }

            using (var ms = new MemoryStream(SyntheticTarBuilder.BuildDdsHeaderBytes(512, 512, "DXT1", 10)))
            {
                Assert.IsTrue(TextureHeaderParser.TryParseHeader(ms, ".dds", null, out var info));
                Assert.AreEqual(512, info.Width);
                Assert.IsFalse(info.HasAlpha);
                // 512*512*0.5 * 4/3 ≈ 174,763 bytes
                Assert.That(info.EstimatedCompressedBytes, Is.InRange(174_000L, 175_500L));
            }
        }
    }
}
