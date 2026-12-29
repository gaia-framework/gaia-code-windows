using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

/// <summary>Only verified catalog entries and earlier steps are selectable. Removing the last step preserves ordering.</summary>
public sealed class WorkflowPlan
{
    private readonly CodeRoutine[] catalog;
    private readonly List<CodeWorkflowChoice> steps = [];

    public WorkflowPlan(CodeCapabilities access, IEnumerable<CodeRoutine> routines)
    {
        if (!access.Workflows || !access.CanRunRoutines || !access.CanReview)
            throw new InvalidOperationException("Workflow access is unavailable.");
        catalog = routines.Where(row => row.Target(access) != null).ToArray();
        Choices = Available().ToArray();
    }

    public CodeRoutine[] Choices { get; private set; }

    private IEnumerable<CodeRoutine> Available() => steps.Count == 8 ? [] : catalog.Where(row =>
        steps.All(item => item.Routine.Id != row.Id) &&
        (row.RequiresPassing == null || steps.Any(item => item.Routine.Id == row.RequiresPassing)));

    public IReadOnlyList<CodeWorkflowChoice> Steps => steps.AsReadOnly();
    public bool CanStart => steps.Count is >= 2 and <= 8;
    public Guid RequestId { get; private set; } = Guid.NewGuid();
    public string Name(string id) => catalog.FirstOrDefault(item => item.Id == id)?.Name ?? id;

    public void Add(string id, IEnumerable<string> after)
    {
        var next = Available().SingleOrDefault(row => row.Id == id) ??
            throw new InvalidOperationException("Choose an available routine after its prerequisites.");
        var gates = new HashSet<string>(after, StringComparer.Ordinal);
        if (next.RequiresPassing != null) gates.Add(next.RequiresPassing);
        var ordered = steps.Select(step => step.Routine.Id).Where(gates.Contains).ToArray();
        if (ordered.Length != gates.Count)
            throw new InvalidOperationException("Only earlier steps can be prerequisites.");
        steps.Add(new(next, ordered));
        RefreshPlan();
    }

    public void Undo()
    {
        if (steps.Count == 0) return;
        steps.RemoveAt(steps.Count - 1);
        RefreshPlan();
    }

    private void RefreshPlan()
    {
        Choices = Available().ToArray();
        RequestId = Guid.NewGuid();
    }
}
