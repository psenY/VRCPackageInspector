using System;

namespace PsenY7.PackageInspector.Security
{
    public sealed class ArchiveLimits
    {
        public long MaxEntrySizeBytes { get; set; } = 512L * 1024L * 1024L;          // 512 MB per entry
        public long MaxTotalUncompressedBytes { get; set; } = 4L * 1024L * 1024L * 1024L; // 4 GB total
        public int MaxEntryCount { get; set; } = 100_000;
        public int MaxPaxHeaderBytes { get; set; } = 1 * 1024 * 1024;                // 1 MB
        public int MaxPathnameBytes { get; set; } = 32 * 1024;                       // 32 KB
        public int MaxYamlReadBytes { get; set; } = 64 * 1024 * 1024;                // 64 MB streaming YAML
        public int MaxPreviewPngBytes { get; set; } = 8 * 1024 * 1024;               // 8 MB preview icon
        public int MaxMetaBytes { get; set; } = 2 * 1024 * 1024;                     // 2 MB .meta
        public long BombRatioThresholdBytes { get; set; } = 10L * 1024L * 1024L;     // apply ratio check above 10 MB
        public double MaxCompressionRatio { get; set; } = 100.0;                     // 100x cap

        public static ArchiveLimits Default => new ArchiveLimits();

        public void ValidateEntrySize(long sizeBytes, string entryName)
        {
            if (sizeBytes < 0)
            {
                throw new InvalidDataExceptionWithEntry($"Negative entry size ({sizeBytes}).", entryName);
            }
            if (sizeBytes > MaxEntrySizeBytes)
            {
                throw new InvalidDataExceptionWithEntry(
                    $"Entry exceeds MaxEntrySizeBytes ({sizeBytes} > {MaxEntrySizeBytes}).", entryName);
            }
        }

        public void ValidateCompressionRatio(long compressedBytes, long uncompressedBytes, string entryName)
        {
            if (compressedBytes <= 0 || uncompressedBytes < BombRatioThresholdBytes)
            {
                return;
            }
            double ratio = (double)uncompressedBytes / compressedBytes;
            if (ratio > MaxCompressionRatio)
            {
                throw new InvalidDataExceptionWithEntry(
                    $"Potential archive bomb detected (ratio {ratio:F1}x > {MaxCompressionRatio:F1}x).", entryName);
            }
        }
    }

    public sealed class InvalidDataExceptionWithEntry : System.IO.InvalidDataException
    {
        public string EntryName { get; }

        public InvalidDataExceptionWithEntry(string message, string entryName)
            : base(string.IsNullOrEmpty(entryName) ? message : $"{message} [entry: {entryName}]")
        {
            EntryName = entryName ?? "";
        }
    }
}
