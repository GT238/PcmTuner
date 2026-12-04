using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace PcmSuite.Tuning.Core.Models
{
    /// <summary>How one line of a checksum correction came out.</summary>
    public enum CorrectionOutcome
    {
        /// <summary>The checksum was already right and was not touched.</summary>
        Unchanged,

        /// <summary>A checksum was wrong and has been corrected.</summary>
        Fixed,

        /// <summary>The correction could not be done, so the image was left as it was.</summary>
        Failed,

        /// <summary>Part of the table could not be read, so that entry was left alone.</summary>
        Skipped,
    }

    /// <summary>One line of a correction report and what it means, so callers do not have to read the words.</summary>
    public sealed record CorrectionLine(string Text, CorrectionOutcome Outcome);

    /// <summary>
    /// What a checksum correction did: the human-readable lines (which are also the list itself, so existing display code keeps working)
    /// plus the counts a caller needs. Callers must not decide success by searching the text.
    /// </summary>
    public sealed class CorrectionResult : IReadOnlyList<string>
    {
        private readonly IReadOnlyList<CorrectionLine> lines;

        public CorrectionResult(IReadOnlyList<CorrectionLine> lines) => this.lines = lines;

        /// <summary>A result made of the given lines.</summary>
        public static CorrectionResult Of(params CorrectionLine[] lines) => new(lines);

        /// <summary>The lines with their outcomes.</summary>
        public IReadOnlyList<CorrectionLine> Lines => this.lines;

        /// <summary>How many checksums were changed.</summary>
        public int FixedCount => this.lines.Count(l => l.Outcome == CorrectionOutcome.Fixed);

        /// <summary>The first line that says the correction failed, or null when none did.</summary>
        public string? Failure => this.lines.FirstOrDefault(l => l.Outcome == CorrectionOutcome.Failed)?.Text;

        /// <summary>True when at least one checksum was changed.</summary>
        public bool Corrected => this.FixedCount > 0;

        public string this[int index] => this.lines[index].Text;

        public int Count => this.lines.Count;

        public IEnumerator<string> GetEnumerator() => this.lines.Select(l => l.Text).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }
}
