using System;
using System.IO;

namespace PsenY7.PackageInspector.Models
{
    public enum AssetCategory
    {
        Other = 0,
        Prefab,
        Scene,
        Material,
        Texture,
        Mesh,
        Shader,
        Animation,
        Controller,
        Audio,
        Script,
        AssetData,
        Font,
        Text
    }

    public static class AssetClassifier
    {
        public static AssetCategory Classify(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return AssetCategory.Other;
            }

            string ext = GetNormalizedExtension(assetPath);
            switch (ext)
            {
                case ".prefab":
                    return AssetCategory.Prefab;
                case ".unity":
                    return AssetCategory.Scene;
                case ".mat":
                    return AssetCategory.Material;
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".psd":
                case ".psb":
                case ".dds":
                case ".exr":
                case ".hdr":
                case ".tif":
                case ".tiff":
                case ".bmp":
                case ".webp":
                    return AssetCategory.Texture;
                case ".fbx":
                case ".obj":
                case ".dae":
                case ".blend":
                case ".glb":
                case ".gltf":
                case ".asset":
                    return ext == ".asset" ? AssetCategory.AssetData : AssetCategory.Mesh;
                case ".shader":
                case ".cginc":
                case ".hlsl":
                case ".shadergraph":
                case ".shadersubgraph":
                case ".compute":
                    return AssetCategory.Shader;
                case ".anim":
                case ".mask":
                    return AssetCategory.Animation;
                case ".controller":
                case ".overridecontroller":
                case ".playable":
                    return AssetCategory.Controller;
                case ".wav":
                case ".mp3":
                case ".ogg":
                case ".flac":
                case ".aiff":
                    return AssetCategory.Audio;
                case ".cs":
                case ".asmdef":
                case ".asmref":
                case ".dll":
                    return AssetCategory.Script;
                case ".ttf":
                case ".otf":
                case ".fontsettings":
                    return AssetCategory.Font;
                case ".txt":
                case ".md":
                case ".json":
                case ".xml":
                case ".yaml":
                case ".yml":
                case ".csv":
                    return AssetCategory.Text;
                default:
                    return AssetCategory.Other;
            }
        }

        public static string GetNormalizedExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                return Path.GetExtension(path).ToLowerInvariant();
            }
            catch
            {
                int dot = path.LastIndexOf('.');
                int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
                if (dot > slash && dot >= 0)
                {
                    return path.Substring(dot).ToLowerInvariant();
                }
                return "";
            }
        }

        public static bool IsYamlCandidate(string ext)
        {
            switch (ext)
            {
                case ".prefab":
                case ".unity":
                case ".mat":
                case ".asset":
                case ".controller":
                case ".overridecontroller":
                case ".anim":
                case ".physicmaterial":
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsTextureExtension(string ext)
        {
            switch (ext)
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".psd":
                case ".psb":
                case ".dds":
                case ".exr":
                case ".hdr":
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsMeshModelExtension(string ext)
        {
            switch (ext)
            {
                case ".fbx":
                case ".obj":
                case ".dae":
                case ".glb":
                case ".gltf":
                case ".blend":
                    return true;
                default:
                    return false;
            }
        }

        public static string GetCategoryIcon(AssetCategory category)
        {
            switch (category)
            {
                case AssetCategory.Prefab: return "[P]";
                case AssetCategory.Scene: return "[S]";
                case AssetCategory.Material: return "[M]";
                case AssetCategory.Texture: return "[T]";
                case AssetCategory.Mesh: return "[3D]";
                case AssetCategory.Shader: return "[SH]";
                case AssetCategory.Animation: return "[AN]";
                case AssetCategory.Controller: return "[AC]";
                case AssetCategory.Audio: return "[AU]";
                case AssetCategory.Script: return "[CS]";
                case AssetCategory.AssetData: return "[DA]";
                case AssetCategory.Font: return "[FN]";
                case AssetCategory.Text: return "[TX]";
                default: return "[F]";
            }
        }

        public static string GetCategoryColorHex(AssetCategory category)
        {
            switch (category)
            {
                case AssetCategory.Prefab: return "#2ecc71";
                case AssetCategory.Scene: return "#16a085";
                case AssetCategory.Material: return "#f39c12";
                case AssetCategory.Texture: return "#3498db";
                case AssetCategory.Mesh: return "#9b59b6";
                case AssetCategory.Shader: return "#e056fd";
                case AssetCategory.Animation:
                case AssetCategory.Controller: return "#1abc9c";
                case AssetCategory.Audio: return "#e67e22";
                case AssetCategory.Script: return "#f1c40f";
                default: return "#dcdde1";
            }
        }
    }
}
