using Gaia.Sdk.Code;
using GaiaCode.Services;
using System.Text.Json;

namespace GaiaCode.ViewModels;

public sealed record QuestionReviewRow(int Index, string Question, string? Answer, bool VoiceConflict = false)
{
    public string Title => $"{Index + 1}. {Question}";

    public string AccessibleLabel => $"Edit question {Index + 1}. {Question} {Answer ?? "Skipped"}" +
        (VoiceConflict ? ". A different voice draft is available." : "");
}

/// <summary>One task's pending group. Local edits take precedence over incoming voice drafts.</summary>
public sealed class QuestionGroup
{
    private sealed record StoredEdit(string Text, bool Skipped);

    private sealed record StoredGroup(int Index, StoredEdit?[] Edits);

    private sealed class Draft(CodeQuestionItem item)
    {
        public CodeQuestionItem Item { get; set; } = item;

        public string Text { get; set; } = item.Draft ?? "";

        public bool Skipped { get; set; } = item.Skipped;

        public bool Edited { get; set; }

        public bool Resolved => Skipped || !string.IsNullOrWhiteSpace(Text);

        public bool HasVoiceChoice => Item.Skipped || !string.IsNullOrWhiteSpace(Item.Draft);

        public bool VoiceConflict => Edited && HasVoiceChoice &&
            (Skipped != Item.Skipped || !Skipped && Text != Item.Draft);

        public void UseVoice()
        {
            Text = Item.Draft ?? "";
            Skipped = Item.Skipped;
            Edited = false;
        }
    }

    private readonly Draft[] drafts;
    private bool navigated;

    internal QuestionGroup(string id, CodeQuestionItem[] items)
    {
        Id = id;
        drafts = items.Select(item => new Draft(item)).ToArray();
        Index = FirstPending();
    }

    public string Id { get; }

    public int Index { get; private set; }

    public int Count => drafts.Length;

    private Draft Selected => drafts[Index];

    public CodeQuestionItem Current => Selected.Item;

    public string Text => Selected.Skipped ? "" : Selected.Text;

    public bool Skipped => Selected.Skipped;

    public bool HasLocalChanges => drafts.Any(draft => draft.Edited);

    public bool HasUserInput => HasLocalChanges || navigated;

    public bool HasVoiceChoice => Selected.HasVoiceChoice;

    public bool CanUseVoice => Selected.VoiceConflict;

    public bool CanSubmit => drafts.All(draft => draft.Resolved);

    public bool CanAdvance => Selected.Resolved && !CanSubmit;

    public int Answered => drafts.Count(draft => draft.Resolved && !draft.Skipped);

    public int SkippedCount => drafts.Count(draft => draft.Skipped);

    public static QuestionGroup? Open(CodePendingQuestion? question)
    {
        if (question?.Items is not { Length: >= 2 and <= 5 } items ||
            items.Any(item => item == null || string.IsNullOrWhiteSpace(item.Id) ||
                string.IsNullOrWhiteSpace(item.Text) || item.Draft?.Length > 4000) ||
            items.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != items.Length)
            return null;

        return new QuestionGroup(question.Id, items);
    }

    public bool Merge(CodePendingQuestion question)
    {
        if (question.Id != Id || question.Items is not { } items || items.Length != Count)
            return false;

        for (var index = 0; index < Count; index++)
        {
            var prior = drafts[index].Item;
            var item = items[index];
            if (item == null || item.Id != prior.Id || item.Text != prior.Text || item.Draft?.Length > 4000)
                return false;
        }

        for (var index = 0; index < Count; index++)
        {
            var draft = drafts[index];
            draft.Item = items[index];
            if (!draft.Edited)
                draft.UseVoice();
        }

        // Follow incoming voice answers until the user navigates or types.
        if (!navigated && !HasLocalChanges)
            Index = FirstPending();
        return true;
    }

    public void Edit(string text)
    {
        if (text == Text) return;

        Selected.Skipped = false;
        Selected.Text = text;
        Selected.Edited = true;
    }

    public void ToggleSkip()
    {
        Selected.Skipped = !Selected.Skipped;
        Selected.Edited = true;

        if (Skipped && !CanSubmit) Advance();
    }

    public void UseVoice() => Selected.UseVoice();

    public QuestionReviewRow[] Review() => drafts.Select((draft, index) =>
        new QuestionReviewRow(index, draft.Item.Text, draft.Skipped ? null : draft.Text.Trim(), draft.VoiceConflict))
        .ToArray();

    public void Move(int offset)
    {
        if (Index + offset < 0 || Index + offset >= Count) return;

        Index += offset;
        navigated = true;
    }

    public void Advance()
    {
        if (CanSubmit) return;

        navigated = true;
        var next = Array.FindIndex(drafts, Index + 1, draft => !draft.Resolved);
        Index = next >= 0 ? next : FirstPending();
    }

    public bool MatchesReplies(CodeClarification[]? replies, int offset)
    {
        if (replies == null || offset < 0 || offset > replies.Length - Count) return false;

        for (var index = 0; index < Count; index++)
            if (replies[offset + index]?.Question != drafts[index].Item.Text)
                return false;

        return true;
    }

    public CodeQuestionReply[] Collect()
    {
        if (!CanSubmit) throw new InvalidOperationException("Answer or skip each question before submitting.");

        return drafts.Select(draft => draft.Skipped
            ? new CodeQuestionReply(draft.Item.Id, Skip: true)
            : new CodeQuestionReply(draft.Item.Id, draft.Text.Trim())).ToArray();
    }

    // Voice-only choices still belong to the server. Do not let an old disk snapshot restore them.
    public EditorDraft Capture(EditorFile file, DateTimeOffset now)
    {
        var edits = drafts.Select(draft => draft.Edited ? new StoredEdit(draft.Text, draft.Skipped) : null).ToArray();
        return new(file.Key, Id, Identity(), JsonSerializer.Serialize(new StoredGroup(Index, edits)), null, now);
    }

    public bool Restore(EditorDraft saved)
    {
        if (saved.Revision != Id || saved.BaseHash != Identity() || HasUserInput) return false;

        var stored = JsonSerializer.Deserialize<StoredGroup>(saved.Text);
        if (stored?.Edits == null || stored.Edits.Length != Count || stored.Index < 0 || stored.Index >= Count ||
            stored.Edits.Any(edit => edit != null && (edit.Text == null || edit.Text.Length > 4000)))
            return false;

        for (var index = 0; index < Count; index++)
        {
            if (stored.Edits[index] is not { } edit) continue;
            drafts[index].Text = edit.Text;
            drafts[index].Skipped = edit.Skipped;
            drafts[index].Edited = true;
        }

        Index = stored.Index;
        navigated = true;
        return true;
    }

    private string Identity() => EditorScope.Hash(drafts.SelectMany(draft =>
        new[] { draft.Item.Id, draft.Item.Text }).ToArray());

    private int FirstPending()
    {
        var next = Array.FindIndex(drafts, draft => !draft.Resolved);
        return next >= 0 ? next : Count - 1;
    }
}
