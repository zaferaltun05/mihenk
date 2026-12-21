namespace FilePilot.Core.Models;

public enum RuleType
{
    FindReplace,
    RegexReplace,
    AddPrefix,
    AddSuffix,
    ChangeCase,
    SequentialNumber,
    AddDatePrefix,
    ChangeExtension,
    OrganizeByCategory,
    OrganizeByDate
}

public enum PlanItemStatus
{
    Ready,
    Unchanged,
    Conflict,
    InvalidName
}

public enum BatchState
{
    InProgress,
    Completed,
    PartiallyCompleted,
    Undone,
    UndoIncomplete
}

public sealed record FileRule
{
    public required RuleType Type { get; init; }
    public bool Enabled { get; init; } = true;
    public string Param1 { get; init; } = "";
    public string Param2 { get; init; } = "";
}

public sealed record PlannedOperation
{
    public required string SourcePath { get; init; }
    public required string DestinationPath { get; init; }
    public required string SourceName { get; init; }
    public required string DestinationRelative { get; init; }
    public required PlanItemStatus Status { get; init; }
    public string? Reason { get; init; }
}

public sealed record DryRunPlan
{
    public required string RootFolder { get; init; }
    public required IReadOnlyList<PlannedOperation> Items { get; init; }
    public int ReadyCount => Items.Count(i => i.Status == PlanItemStatus.Ready);
    public int UnchangedCount => Items.Count(i => i.Status == PlanItemStatus.Unchanged);
    public int ConflictCount => Items.Count(i => i.Status is PlanItemStatus.Conflict or PlanItemStatus.InvalidName);
}

public enum MoveStatus { Pending, Completed, Failed, Reverted }

public sealed class ExecutedMove
{
    public string SourcePath { get; set; } = "";
    public string DestinationPath { get; set; } = "";
    public MoveStatus Status { get; set; } = MoveStatus.Pending;
    public bool Reverted { get; set; }
    public ExecutedMove() { }
    public ExecutedMove(string src, string dst, MoveStatus status = MoveStatus.Pending)
    {
        SourcePath = src; DestinationPath = dst; Status = status;
    }
}

public sealed class ExecutionJournal
{
    public required string BatchId { get; init; }
    public required DateTimeOffset ExecutedAtUtc { get; init; }
    public required string RootFolder { get; init; }
    public BatchState State { get; set; } = BatchState.InProgress;
    public required List<ExecutedMove> Moves { get; init; }
    /// <summary>Folders this batch made; undo removes them again when they are empty.</summary>
    public List<string> CreatedFolders { get; init; } = [];
    public List<string> Errors { get; init; } = [];
    public bool Undone { get; set; }
}
