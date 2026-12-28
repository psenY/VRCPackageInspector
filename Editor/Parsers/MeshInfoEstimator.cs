using System;
using System.IO;
using PsenY7.PackageInspector.Models;

namespace PsenY7.PackageInspector.Parsers
{
    public static class MeshInfoEstimator
    {
        public static MeshAssetInfo EstimateFromStream(Stream stream, string fileExtension, long fileSizeBytes)
        {
            string ext = (fileExtension ?? "").ToLowerInvariant();
            var info = new MeshAssetInfo
            {
                Format = ext.TrimStart('.').ToUpperInvariant(),
                FileSizeBytes = fileSizeBytes
            };

            if (ext == ".obj" && stream != null && fileSizeBytes > 0 && fileSizeBytes <= 32L * 1024 * 1024)
            {
                int verts = 0;
                int tris = 0;
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true, 4096, true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length < 2) continue;
                        if (line[0] == 'v' && line[1] == ' ')
                        {
                            verts++;
                        }
                        else if (line[0] == 'f' && line[1] == ' ')
                        {
                            int parts = CountSpaceTokens(line, 2);
                            if (parts >= 3) tris += parts - 2;
                        }
                    }
                }
                info.EstimatedVertexCount = verts;
                info.EstimatedTriangleCount = tris;
                info.HasExactCounts = true;
            }
            else if (ext == ".fbx")
            {
                // Heuristic fallback for binary FBX without full FBX SDK parsing
                info.Format = "FBX";
                info.HasExactCounts = false;
            }

            return info;
        }

        private static int CountSpaceTokens(string s, int startIdx)
        {
            int count = 0;
            bool inToken = false;
            for (int i = startIdx; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\t')
                {
                    inToken = false;
                }
                else if (!inToken)
                {
                    inToken = true;
                    count++;
                }
            }
            return count;
        }
    }
}
