using System;
using System.Collections.Generic;

namespace PsenY7.PackageInspector.Parsers
{
    public enum KnownScriptKind
    {
        Unknown = 0,
        VrcPhysBoneDll,
        VrcSdk3ADll,
        VrcFury,
        ModularAvatarMergeArmature,
        ModularAvatarMenuInstaller,
        ModularAvatarMenuItem,
        ModularAvatarParameters,
        ModularAvatarMergeAnimator,
        ModularAvatarShapeChanger,
        ModularAvatarBlendshapeSync,
        AaoTraceAndOptimize,
        AaoMergePhysBone
    }

    public static class UnityGuidDatabase
    {
        // Verified script/DLL GUIDs from local VRChat SDK 3.10.x / VRCFury / Modular Avatar / AAO packages
        public const string VrcPhysBoneDllGuid = "2a2c05204084d904aa4945ccff20d8e5";
        public const string VrcSdk3ADllGuid = "67cc4cb7839cd3741b63733d5adf0442";
        public const string VrcFuryGuid = "d9e94e501a2d4c95bff3d5601013d923";

        private static readonly Dictionary<string, KnownScriptKind> ScriptGuidMap =
            new Dictionary<string, KnownScriptKind>(StringComparer.OrdinalIgnoreCase)
            {
                { VrcPhysBoneDllGuid, KnownScriptKind.VrcPhysBoneDll },
                { VrcSdk3ADllGuid, KnownScriptKind.VrcSdk3ADll },
                { VrcFuryGuid, KnownScriptKind.VrcFury },
                { "2df373bf91cf30b4bbd495e11cb1a2ec", KnownScriptKind.ModularAvatarMergeArmature },
                { "7ef83cb0c23d4d7c9d41021e544a1978", KnownScriptKind.ModularAvatarMenuInstaller },
                { "3b29d45007c5493d926d2cd45a489529", KnownScriptKind.ModularAvatarMenuItem },
                { "71a96d4ea0c344f39e277d82035bf9bd", KnownScriptKind.ModularAvatarParameters },
                { "1bb122659f724ebf85fe095ac02dc339", KnownScriptKind.ModularAvatarMergeAnimator },
                { "2db441f589c3407bb6fb5f02ff8ab541", KnownScriptKind.ModularAvatarShapeChanger },
                { "6fd7cab7d93b403280f2f9da978d8a4f", KnownScriptKind.ModularAvatarBlendshapeSync },
                { "8ad67726f6714ccbbb27913837ce7b15", KnownScriptKind.AaoTraceAndOptimize },
                { "2650884bd6834672915418cf56ffbfde", KnownScriptKind.AaoMergePhysBone }
            };

        // Unity built-in resource GUIDs that should not be flagged as missing shaders
        public static readonly HashSet<string> BuiltInUnityResourceGuids =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "0000000000000000f000000000000000", // unity_builtin_extra
                "0000000000000000e000000000000000", // unity default resources
                "0000000000000000d000000000000000"
            };

        public static KnownScriptKind ClassifyScriptGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return KnownScriptKind.Unknown;
            return ScriptGuidMap.TryGetValue(guid, out var kind) ? kind : KnownScriptKind.Unknown;
        }

        public static string GetFriendlyName(KnownScriptKind kind)
        {
            switch (kind)
            {
                case KnownScriptKind.ModularAvatarMergeArmature: return "MA MergeArmature";
                case KnownScriptKind.ModularAvatarMenuInstaller: return "MA MenuInstaller";
                case KnownScriptKind.ModularAvatarMenuItem: return "MA MenuItem";
                case KnownScriptKind.ModularAvatarParameters: return "MA Parameters";
                case KnownScriptKind.ModularAvatarMergeAnimator: return "MA MergeAnimator";
                case KnownScriptKind.ModularAvatarShapeChanger: return "MA ShapeChanger";
                case KnownScriptKind.ModularAvatarBlendshapeSync: return "MA BlendshapeSync";
                case KnownScriptKind.AaoTraceAndOptimize: return "AAO TraceAndOptimize";
                case KnownScriptKind.AaoMergePhysBone: return "AAO MergePhysBone";
                case KnownScriptKind.VrcFury: return "VRCFury";
                case KnownScriptKind.VrcPhysBoneDll: return "VRC.SDK3.Dynamics.PhysBone";
                case KnownScriptKind.VrcSdk3ADll: return "VRCSDK3A";
                default: return "";
            }
        }
    }
}
