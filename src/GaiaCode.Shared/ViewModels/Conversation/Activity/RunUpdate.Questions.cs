using System.Globalization;
using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed partial class RunUpdate
{
    /// <summary>Match each activity marker once by its turn-local index, even for repeated question text.</summary>
    private sealed class ResolvedQuestions(CodeClarification[] replies)
    {
        private const string Prefix = "clarification:";
        private readonly bool[] placed = new bool[replies.Length];

        public void AddMarker(List<RunUpdate> timeline, CodeRunEntry marker)
        {
            if (marker.Id is not { } id || !id.StartsWith(Prefix, StringComparison.Ordinal) ||
                !int.TryParse(id.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
                index >= replies.Length || placed[index] || !HasQuestion(index))
                return;

            placed[index] = true;
            timeline.Add(Reply(replies[index], marker.At));
        }

        public void AddUnmarked(List<RunUpdate> timeline, bool omitted)
        {
            // A truncated run can have older replies whose marker was evicted. Do not invent timestamps.
            var remaining = Enumerable.Range(0, replies.Length)
                .Where(i => !placed[i] && HasQuestion(i))
                .Select(i => Reply(replies[i], default));
            if (omitted) timeline.InsertRange(0, remaining);
            else timeline.AddRange(remaining);
        }

        private bool HasQuestion(int index) => !string.IsNullOrWhiteSpace(replies[index]?.Question);

        private static RunUpdate Reply(CodeClarification reply, DateTimeOffset timestamp) =>
            new(ClarificationKind, reply.Question, timestamp) { Response = reply.Answer ?? "Skipped" };
    }
}
