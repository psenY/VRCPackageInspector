using System.Collections.Generic;

namespace PsenY7.PackageInspector.ProjectDiff
{
    public enum DiffStatus
    {
        Unknown = 0,
        New,
        Same,
        Overwrite,
        Moved,
        GuidConflict
    }

    public sealed class ProjectDiffResult
    {
        public string ArchiveGuid { get; set; } = "";
        public string ArchivePath { get; set; } = "";
        public DiffStatus Status { get; set; } = DiffStatus.Unknown;
        public string ExistingProjectPathForGuid { get; set; } = "";
        public string ExistingProjectGuidAtPath { get; set; } = "";
        public long ExistingFileSizeBytes { get; set; } = -1;
        public string VersionHint { get; set; } = "";
        public string Detail { get; set; } = "";
    }

    public sealed class MissingShaderInfo
    {
        public string ShaderGuid { get; set; } = "";
        public List<string> ReferencingMaterials { get; } = new List<string>();
    }

    public sealed class ProjectDiffSummary
    {
        public int NewCount { get; set; }
        public int SameCount { get; set; }
        public int OverwriteCount { get; set; }
        public int MovedCount { get; set; }
        public int GuidConflictCount { get; set; }
        public List<ProjectDiffResult> Results { get; } = new List<ProjectDiffResult>();
        public List<MissingShaderInfo> MissingShaders { get; } = new List<MissingShaderInfo>();
        public List<string> VersionHints { get; } = new List<string>();
    }
}
