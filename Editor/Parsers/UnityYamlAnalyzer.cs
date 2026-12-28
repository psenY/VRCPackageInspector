using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Parsers
{
    /// <summary>
    /// Fast, allocation-lean line-streaming Unity YAML analyzer.
    /// Splits documents on "--- !u!<classID> &<fileID>", classifies MonoBehaviours by verified script/DLL GUIDs
    /// with single-per-document field-signature fallback (no regex overcounting!).
    /// </summary>
    public static class UnityYamlAnalyzer
    {
        public static YamlComponentSummary AnalyzeStream(
            Stream stream,
            string assetPath,
            CancellationToken cancellationToken = default)
        {
            var summary = new YamlComponentSummary
            {
                Path = assetPath ?? "",
                Name = SafeFileNameWithoutExtension(assetPath)
            };

            if (stream == null)
            {
                return summary;
            }

            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 8192, leaveOpen: true))
            {
                string firstLine = reader.ReadLine();
                if (firstLine == null)
                {
                    return summary;
                }

                // Strip BOM if present
                if (firstLine.Length > 0 && firstLine[0] == '\uFEFF')
                {
                    firstLine = firstLine.Substring(1);
                }

                // Detect binary Unity serialized assets (not YAML text)
                if (!firstLine.StartsWith("%YAML", StringComparison.Ordinal) &&
                    !firstLine.StartsWith("--- !u!", StringComparison.Ordinal))
                {
                    summary.IsBinaryOrUnsupported = true;
                    return summary;
                }

                var doc = new DocumentState();
                ProcessLine(firstLine, ref doc, summary);

                string line;
                int lineCounter = 0;
                while ((line = reader.ReadLine()) != null)
                {
                    if ((++lineCounter & 0x3FF) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    ProcessLine(line, ref doc, summary);
                }

                FinalizeDocument(ref doc, summary);
            }

            return summary;
        }

        public static MaterialAssetInfo AnalyzeMaterialStream(
            Stream stream,
            string assetPath,
            CancellationToken cancellationToken = default)
        {
            var info = new MaterialAssetInfo
            {
                AssetPath = assetPath ?? "",
                MaterialName = SafeFileNameWithoutExtension(assetPath)
            };

            if (stream == null) return info;

            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: true))
            {
                bool inTexEnvs = false;
                string line;
                int lineCounter = 0;
                while ((line = reader.ReadLine()) != null)
                {
                    if ((++lineCounter & 0x1FF) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    string trimmed = line.Trim();
                    if (trimmed.StartsWith("m_Name:", StringComparison.Ordinal))
                    {
                        string val = trimmed.Substring(7).Trim().Trim('"', '\'');
                        if (!string.IsNullOrEmpty(val))
                        {
                            info.MaterialName = val;
                        }
                    }
                    else if (trimmed.StartsWith("m_Shader:", StringComparison.Ordinal))
                    {
                        if (TryExtractGuid(trimmed, out string shaderGuid))
                        {
                            info.ShaderGuid = shaderGuid;
                        }
                        if (TryExtractFileId(trimmed, out long shaderFileId))
                        {
                            info.ShaderFileId = shaderFileId;
                        }
                    }
                    else if (trimmed.StartsWith("m_TexEnvs:", StringComparison.Ordinal))
                    {
                        inTexEnvs = true;
                    }
                    else if (trimmed.StartsWith("m_Floats:", StringComparison.Ordinal) ||
                             trimmed.StartsWith("m_Colors:", StringComparison.Ordinal) ||
                             trimmed.StartsWith("m_Ints:", StringComparison.Ordinal))
                    {
                        inTexEnvs = false;
                    }
                    else if (inTexEnvs && trimmed.StartsWith("m_Texture:", StringComparison.Ordinal))
                    {
                        if (TryExtractGuid(trimmed, out string texGuid))
                        {
                            info.ReferencedTextureGuids.Add(texGuid);
                        }
                    }
                }
            }

            return info;
        }

        private static void ProcessLine(string rawLine, ref DocumentState doc, YamlComponentSummary summary)
        {
            if (rawLine.StartsWith("--- !u!", StringComparison.Ordinal))
            {
                FinalizeDocument(ref doc, summary);
                doc = new DocumentState
                {
                    Active = true,
                    ClassId = ParseClassId(rawLine)
                };
                return;
            }

            if (!doc.Active) return;

            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0) return;

            if (doc.ClassId == 114) // MonoBehaviour
            {
                if (trimmed.StartsWith("m_Script:", StringComparison.Ordinal))
                {
                    if (TryExtractGuid(trimmed, out string guid))
                    {
                        doc.ScriptGuid = guid;
                        doc.ScriptKind = UnityGuidDatabase.ClassifyScriptGuid(guid);
                    }
                }
                else if (trimmed.StartsWith("pull:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("spring:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("rootTransform:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("multiChildType:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("isAnimated:", StringComparison.Ordinal))
                {
                    doc.HasPhysBoneField = true;
                }
                else if (trimmed.StartsWith("shapeType:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("insideBounds:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("bonesAsSpheres:", StringComparison.Ordinal))
                {
                    doc.HasPhysBoneColliderField = true;
                }
                else if (trimmed.StartsWith("m_Damping:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("m_Elasticity:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("m_Stiffness:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("m_Inert:", StringComparison.Ordinal))
                {
                    doc.HasDynamicBoneField = true;
                }
                else if (trimmed.StartsWith("m_Direction:", StringComparison.Ordinal))
                {
                    doc.HasDynamicBoneDirection = true;
                }
                else if (trimmed.StartsWith("m_Center:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("m_Bound:", StringComparison.Ordinal))
                {
                    doc.HasDynamicBoneColliderCue = true;
                }
                else if (trimmed.StartsWith("ViewPosition:", StringComparison.Ordinal) ||
                         trimmed.StartsWith("baseAnimationLayers:", StringComparison.Ordinal))
                {
                    doc.HasVrcAvatarDescriptorField = true;
                }
                else if (trimmed.StartsWith("controls:", StringComparison.Ordinal))
                {
                    doc.HasVrcExpressionsMenuField = true;
                }
                else if (doc.ScriptKind == KnownScriptKind.VrcFury &&
                         trimmed.StartsWith("type:", StringComparison.Ordinal))
                {
                    string typeName = trimmed.Substring(5).Trim().Trim('"', '\'');
                    if (typeName.StartsWith("VF.Model.Feature.", StringComparison.Ordinal))
                    {
                        string shortName = typeName.Substring("VF.Model.Feature.".Length);
                        int comma = shortName.IndexOf(',');
                        if (comma > 0) shortName = shortName.Substring(0, comma);
                        if (!string.IsNullOrEmpty(shortName))
                        {
                            summary.VrcFuryFeatureTypes.Add(shortName);
                        }
                    }
                }
            }
            else if (doc.ClassId == 21) // Material
            {
                if (trimmed.StartsWith("m_Shader:", StringComparison.Ordinal) && TryExtractGuid(trimmed, out string sGuid))
                {
                    summary.ReferencedShaderGuids.Add(sGuid);
                }
                else if (trimmed.StartsWith("m_Texture:", StringComparison.Ordinal) && TryExtractGuid(trimmed, out string tGuid))
                {
                    summary.ReferencedTextureGuids.Add(tGuid);
                }
            }
        }

        private static void FinalizeDocument(ref DocumentState doc, YamlComponentSummary summary)
        {
            if (!doc.Active) return;

            switch (doc.ClassId)
            {
                case 1:
                    summary.GameObjectCount++;
                    break;
                case 4:
                case 224:
                    summary.TransformCount++;
                    break;
                case 23:
                    summary.MeshRendererCount++;
                    break;
                case 82:
                    summary.AudioSourceCount++;
                    break;
                case 95:
                    summary.AnimatorCount++;
                    break;
                case 108:
                    summary.LightCount++;
                    break;
                case 137:
                    summary.SkinnedMeshCount++;
                    break;
                case 198:
                    summary.ParticleSystemCount++;
                    break;
                case 114:
                    summary.MonoBehaviourCount++;
                    ClassifyMonoBehaviour(ref doc, summary);
                    break;
            }

            doc.Active = false;
        }

        private static void ClassifyMonoBehaviour(ref DocumentState doc, YamlComponentSummary summary)
        {
            switch (doc.ScriptKind)
            {
                case KnownScriptKind.VrcPhysBoneDll:
                    if (doc.HasPhysBoneColliderField && !doc.HasPhysBoneField)
                    {
                        summary.PhysBoneColliderCount++;
                    }
                    else if (doc.HasPhysBoneField)
                    {
                        summary.PhysBoneCount++;
                    }
                    return;

                case KnownScriptKind.VrcSdk3ADll:
                    if (doc.HasVrcAvatarDescriptorField)
                    {
                        summary.HasVrcAvatarDescriptor = true;
                    }
                    if (doc.HasVrcExpressionsMenuField)
                    {
                        summary.HasVrcExpressionsMenu = true;
                    }
                    return;

                case KnownScriptKind.VrcFury:
                    summary.VrcFuryCount++;
                    summary.NDMFComponentCount++;
                    return;

                case KnownScriptKind.ModularAvatarMergeArmature:
                case KnownScriptKind.ModularAvatarMenuInstaller:
                case KnownScriptKind.ModularAvatarMenuItem:
                case KnownScriptKind.ModularAvatarParameters:
                case KnownScriptKind.ModularAvatarMergeAnimator:
                case KnownScriptKind.ModularAvatarShapeChanger:
                case KnownScriptKind.ModularAvatarBlendshapeSync:
                    summary.ModularAvatarCount++;
                    summary.NDMFComponentCount++;
                    summary.ModularAvatarComponentNames.Add(UnityGuidDatabase.GetFriendlyName(doc.ScriptKind));
                    return;

                case KnownScriptKind.AaoTraceAndOptimize:
                case KnownScriptKind.AaoMergePhysBone:
                    summary.AaoComponentCount++;
                    summary.NDMFComponentCount++;
                    summary.AaoComponentNames.Add(UnityGuidDatabase.GetFriendlyName(doc.ScriptKind));
                    return;
            }

            // Fallback field-signature detection (ONE count per YAML document!)
            if (doc.HasPhysBoneField)
            {
                summary.PhysBoneCount++;
            }
            else if (doc.HasPhysBoneColliderField)
            {
                summary.PhysBoneColliderCount++;
            }
            else if (doc.HasDynamicBoneField)
            {
                summary.DynamicBoneCount++;
            }
            else if (doc.HasDynamicBoneDirection && doc.HasDynamicBoneColliderCue)
            {
                summary.DynamicBoneColliderCount++;
            }
            else if (doc.HasVrcAvatarDescriptorField)
            {
                summary.HasVrcAvatarDescriptor = true;
            }
        }

        private static int ParseClassId(string headerLine)
        {
            // Format: "--- !u!<classID> &<fileID>"
            int start = 7;
            int end = start;
            while (end < headerLine.Length && headerLine[end] >= '0' && headerLine[end] <= '9')
            {
                end++;
            }
            if (end > start &&
                int.TryParse(headerLine.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                return id;
            }
            return -1;
        }

        public static bool TryExtractGuid(string line, out string guid)
        {
            guid = "";
            int idx = line.IndexOf("guid:", StringComparison.Ordinal);
            if (idx < 0) return false;
            int start = idx + 5;
            while (start < line.Length && (line[start] == ' ' || line[start] == '\t')) start++;
            int end = start;
            while (end < line.Length && IsHex(line[end])) end++;
            if (end - start == 32)
            {
                guid = line.Substring(start, 32).ToLowerInvariant();
                return true;
            }
            return false;
        }

        private static bool TryExtractFileId(string line, out long fileId)
        {
            fileId = 0;
            int idx = line.IndexOf("fileID:", StringComparison.Ordinal);
            if (idx < 0) return false;
            int start = idx + 7;
            while (start < line.Length && (line[start] == ' ' || line[start] == '\t')) start++;
            int end = start;
            if (end < line.Length && line[end] == '-') end++;
            while (end < line.Length && line[end] >= '0' && line[end] <= '9') end++;
            if (end > start)
            {
                return long.TryParse(line.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out fileId);
            }
            return false;
        }

        private static bool IsHex(char c) =>
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

        private static string SafeFileNameWithoutExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                return Path.GetFileNameWithoutExtension(path);
            }
            catch
            {
                return path;
            }
        }

        private struct DocumentState
        {
            public bool Active;
            public int ClassId;
            public string ScriptGuid;
            public KnownScriptKind ScriptKind;
            public bool HasPhysBoneField;
            public bool HasPhysBoneColliderField;
            public bool HasDynamicBoneField;
            public bool HasDynamicBoneDirection;
            public bool HasDynamicBoneColliderCue;
            public bool HasVrcAvatarDescriptorField;
            public bool HasVrcExpressionsMenuField;
        }
    }
}
