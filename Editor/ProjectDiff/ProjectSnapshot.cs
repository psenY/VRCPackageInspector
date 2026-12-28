using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace PsenY7.PackageInspector.ProjectDiff
{
    /// <summary>
    /// Thread-safe snapshot of the current Unity project's AssetDatabase GUIDs and paths.
    /// Build strictly on the Unity main thread; pass into ProjectDiffEngine on any thread!
    /// </summary>
    public sealed class ProjectSnapshot
    {
        public Dictionary<string, string> GuidToPath { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> PathToGuid { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, long> PathToFileSize { get; } =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> KnownShaderGuids { get; } =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void AddAsset(string guid, string assetPath, long fileSizeBytes = -1, bool isShader = false)
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            string normPath = assetPath.Replace('\\', '/');
            if (!string.IsNullOrEmpty(guid))
            {
                string normGuid = guid.ToLowerInvariant();
                GuidToPath[normGuid] = normPath;
                PathToGuid[normPath] = normGuid;
                if (isShader)
                {
                    KnownShaderGuids.Add(normGuid);
                }
            }
            if (fileSizeBytes >= 0)
            {
                PathToFileSize[normPath] = fileSizeBytes;
            }
        }

        public static ProjectSnapshot CaptureFromAssetDatabase()
        {
            var snapshot = new ProjectSnapshot();
            string[] allGuids = AssetDatabase.FindAssets("");
            string projectRoot = Directory.GetCurrentDirectory();

            for (int i = 0; i < allGuids.Length; i++)
            {
                string guid = allGuids[i];
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(assetPath)) continue;

                long size = -1;
                try
                {
                    string full = Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(full))
                    {
                        size = new FileInfo(full).Length;
                    }
                }
                catch
                {
                    size = -1;
                }

                string ext = Path.GetExtension(assetPath).ToLowerInvariant();
                bool isShader = ext == ".shader" || ext == ".shadergraph";
                snapshot.AddAsset(guid, assetPath, size, isShader);
            }

            // Capture shaders across packages/built-in as well
            string[] shaderGuids = AssetDatabase.FindAssets("t:Shader");
            for (int i = 0; i < shaderGuids.Length; i++)
            {
                snapshot.KnownShaderGuids.Add(shaderGuids[i].ToLowerInvariant());
            }

            return snapshot;
        }
    }
}
