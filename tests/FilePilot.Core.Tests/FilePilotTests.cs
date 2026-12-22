using FilePilot.Core.Engine;
using FilePilot.Core.Models;
using Xunit;

namespace FilePilot.Core.Tests;

public sealed class FilePilotTests
{
    [Fact]
    public void RuleEngine_And_OperationExecutor_ExecuteAndUndoRoundTrip()
    {
        string workDir = Path.Combine(Path.GetTempPath(), $"fp-work-{Guid.NewGuid():N}");
        string journalDir = Path.Combine(Path.GetTempPath(), $"fp-journal-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);

        try
        {
            string f1 = Path.Combine(workDir, "My Holiday Photo.jpg");
            string f2 = Path.Combine(workDir, "Budget Report 2026.pdf");
            File.WriteAllText(f1, "jpg-data");
            File.WriteAllText(f2, "pdf-data");

            var rules = new List<FileRule>
            {
                new() { Type = RuleType.ChangeCase, Param1 = "slug" },
                new() { Type = RuleType.OrganizeByCategory }
            };

            var plan = RuleEngine.BuildPlan(workDir, rules);
            Assert.Equal(2, plan.ReadyCount);
            Assert.Equal(0, plan.ConflictCount);
            Assert.Contains(plan.Items, i => i.DestinationRelative == Path.Combine("Images", "my-holiday-photo.jpg"));
            Assert.Contains(plan.Items, i => i.DestinationRelative == Path.Combine("Documents", "budget-report-2026.pdf"));

            var exec = new OperationExecutor(journalDir);
            var journal = exec.Execute(plan);
            Assert.Equal(2, journal.Moves.Count);
            Assert.Empty(journal.Errors);
            Assert.False(File.Exists(f1));
            Assert.True(File.Exists(Path.Combine(workDir, "Images", "my-holiday-photo.jpg")));

            // Full Undo
            var undone = exec.Undo(journal.BatchId);
            Assert.True(undone.Undone);
            Assert.True(File.Exists(f1));
            Assert.True(File.Exists(f2));
        }
        finally
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            if (Directory.Exists(journalDir)) Directory.Delete(journalDir, true);
        }
    }

    [Fact]
    public void RuleEngine_DetectsDuplicateTargetConflicts_AndBlocksExecution()
    {
        string workDir = Path.Combine(Path.GetTempPath(), $"fp-conf-{Guid.NewGuid():N}");
        string journalDir = Path.Combine(Path.GetTempPath(), $"fp-confj-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);

        try
        {
            File.WriteAllText(Path.Combine(workDir, "a.txt"), "1");
            File.WriteAllText(Path.Combine(workDir, "b.txt"), "2");

            var rules = new List<FileRule>
            {
                new() { Type = RuleType.RegexReplace, Param1 = ".+", Param2 = "same" }
            };

            var plan = RuleEngine.BuildPlan(workDir, rules);
            Assert.Equal(2, plan.ConflictCount);

            var exec = new OperationExecutor(journalDir);
            Assert.Throws<InvalidOperationException>(() => exec.Execute(plan));
        }
        finally
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            if (Directory.Exists(journalDir)) Directory.Delete(journalDir, true);
        }
    }

    [Fact]
    public void RuleEngine_InvalidFilenameCharsAndEmptyFolder_HandledSafely()
    {
        string workDir = Path.Combine(Path.GetTempPath(), $"fp-inv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        try
        {
            // Empty folder -> 0 items, no crash
            var emptyPlan = RuleEngine.BuildPlan(workDir, [new() { Type = RuleType.OrganizeByCategory }]);
            Assert.Empty(emptyPlan.Items);
            Assert.Equal(0, emptyPlan.ConflictCount);

            // Invalid characters -> flagged InvalidName, never executed
            File.WriteAllText(Path.Combine(workDir, "doc.txt"), "hello");
            var badPlan = RuleEngine.BuildPlan(workDir, [new() { Type = RuleType.AddPrefix, Param1 = "bad?name:*" }]);
            Assert.Equal(1, badPlan.ConflictCount);
            Assert.Equal(PlanItemStatus.InvalidName, badPlan.Items[0].Status);

            // Malformed regex -> does not crash
            var regexPlan = RuleEngine.BuildPlan(workDir, [new() { Type = RuleType.RegexReplace, Param1 = "[unclosed", Param2 = "x" }]);
            Assert.Single(regexPlan.Items);
            Assert.Equal(PlanItemStatus.Unchanged, regexPlan.Items[0].Status);
        }
        finally
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
        }
    }

    [Fact]
    public void OperationExecutor_FailedUndo_DoesNotMarkBatchAsUndone()
    {
        string workDir = Path.Combine(Path.GetTempPath(), $"fp-failundo-{Guid.NewGuid():N}");
        string journalDir = Path.Combine(Path.GetTempPath(), $"fp-failundoj-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        try
        {
            string f1 = Path.Combine(workDir, "alpha.txt");
            File.WriteAllText(f1, "original");
            var plan = RuleEngine.BuildPlan(workDir, [new() { Type = RuleType.AddPrefix, Param1 = "new_" }]);
            var exec = new OperationExecutor(journalDir);
            var j = exec.Execute(plan);
            Assert.Equal(BatchState.Completed, j.State);

            // Occupy the original source path so Undo cannot safely overwrite it
            File.WriteAllText(f1, "blocking-file");
            var undoRes = exec.Undo(j.BatchId);

            Assert.False(undoRes.Undone);
            Assert.Equal(BatchState.UndoIncomplete, undoRes.State);
            Assert.NotEmpty(undoRes.Errors);
            Assert.Single(exec.FindIncompleteBatches());

            // Remove blocker and retry Undo -> now succeeds completely
            File.Delete(f1);
            var retry = exec.Undo(j.BatchId);
            Assert.True(retry.Undone);
            Assert.Equal(BatchState.Undone, retry.State);
            Assert.Equal("original", File.ReadAllText(f1));
        }
        finally
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            if (Directory.Exists(journalDir)) Directory.Delete(journalDir, true);
        }
    }

    [Fact]
    public void OperationExecutor_CrashRecovery_DetectsInProgressWalAndReverts()
    {
        string workDir = Path.Combine(Path.GetTempPath(), $"fp-crash-{Guid.NewGuid():N}");
        string journalDir = Path.Combine(Path.GetTempPath(), $"fp-crashj-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(journalDir);
        try
        {
            string orig = Path.Combine(workDir, "doc.txt");
            string moved = Path.Combine(workDir, "moved_doc.txt");
            File.WriteAllText(moved, "payload");

            // Simulate a WAL left behind by an abrupt crash mid-batch
            string unmovedOrig = Path.Combine(workDir, "unmoved.txt");
            File.WriteAllText(unmovedOrig, "untouched");
            var crashed = new ExecutionJournal
            {
                BatchId = "20261221-crashed",
                ExecutedAtUtc = DateTimeOffset.UtcNow,
                RootFolder = workDir,
                State = BatchState.InProgress,
                Moves = [new ExecutedMove(orig, moved, MoveStatus.Completed), new ExecutedMove(unmovedOrig, Path.Combine(workDir, "moved_unmoved.txt"), MoveStatus.Pending)]
            };
            File.WriteAllText(Path.Combine(journalDir, $"{crashed.BatchId}.json"),
                System.Text.Json.JsonSerializer.Serialize(crashed, OperationExecutor.JsonOpts));

            var exec = new OperationExecutor(journalDir);
            var incomplete = exec.FindIncompleteBatches();
            Assert.Single(incomplete);

            var recovered = exec.Undo(crashed.BatchId);
            Assert.True(recovered.Undone);
            Assert.True(File.Exists(orig));
            Assert.False(File.Exists(moved));
        }
        finally
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            if (Directory.Exists(journalDir)) Directory.Delete(journalDir, true);
        }
    }

    [Fact]
    public void OperationExecutor_PendingMovePhysicallyMovedBeforeCrash_IsRevertedSafely()
    {
        string workDir = Path.Combine(Path.GetTempPath(), $"fp-pend-{Guid.NewGuid():N}");
        string journalDir = Path.Combine(Path.GetTempPath(), $"fp-pendj-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(journalDir);
        try
        {
            string src = Path.Combine(workDir, "invoice.pdf");
            string dst = Path.Combine(workDir, "2026_invoice.pdf");
            // Simulate crash AFTER File.Move succeeded on disk but BEFORE Status=Completed was flushed!
            File.WriteAllText(dst, "real-pdf-bytes");

            var wal = new ExecutionJournal
            {
                BatchId = "20261221-pending-moved",
                ExecutedAtUtc = DateTimeOffset.UtcNow,
                RootFolder = workDir,
                State = BatchState.InProgress,
                Moves = [new ExecutedMove(src, dst, MoveStatus.Pending)]
            };
            File.WriteAllText(Path.Combine(journalDir, $"{wal.BatchId}.json"),
                System.Text.Json.JsonSerializer.Serialize(wal, OperationExecutor.JsonOpts));

            var exec = new OperationExecutor(journalDir);
            var res = exec.Undo(wal.BatchId);

            Assert.True(res.Undone);
            Assert.True(File.Exists(src));
            Assert.False(File.Exists(dst));
            Assert.Equal("real-pdf-bytes", File.ReadAllText(src));
        }
        finally
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            if (Directory.Exists(journalDir)) Directory.Delete(journalDir, true);
        }
    }

    [Fact]
    public void OperationExecutor_PendingMoveAmbiguousBothExist_NeverOverwrites()
    {
        string workDir = Path.Combine(Path.GetTempPath(), $"fp-amb-{Guid.NewGuid():N}");
        string journalDir = Path.Combine(Path.GetTempPath(), $"fp-ambj-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(journalDir);
        try
        {
            string src = Path.Combine(workDir, "a.txt");
            string dst = Path.Combine(workDir, "b.txt");
            File.WriteAllText(src, "src-data");
            File.WriteAllText(dst, "dst-data");

            var wal = new ExecutionJournal
            {
                BatchId = "20261221-pending-ambiguous",
                ExecutedAtUtc = DateTimeOffset.UtcNow,
                RootFolder = workDir,
                State = BatchState.InProgress,
                Moves = [new ExecutedMove(src, dst, MoveStatus.Pending)]
            };
            File.WriteAllText(Path.Combine(journalDir, $"{wal.BatchId}.json"),
                System.Text.Json.JsonSerializer.Serialize(wal, OperationExecutor.JsonOpts));

            var exec = new OperationExecutor(journalDir);
            var res = exec.Undo(wal.BatchId);

            Assert.False(res.Undone);
            Assert.Equal(BatchState.UndoIncomplete, res.State);
            Assert.Contains(res.Errors, e => e.Contains("Ambiguous Pending", StringComparison.OrdinalIgnoreCase));
            // Neither file overwritten!
            Assert.Equal("src-data", File.ReadAllText(src));
            Assert.Equal("dst-data", File.ReadAllText(dst));
        }
        finally
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            if (Directory.Exists(journalDir)) Directory.Delete(journalDir, true);
        }
    }

    [Fact]
    public void OperationExecutor_UndoRemovesOnlyTheEmptyFoldersItMade()
    {
        var work = Directory.CreateTempSubdirectory("fp-folders-").FullName;
        var journal = Directory.CreateTempSubdirectory("fp-foldersj-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(work, "Ready"));
            foreach (var f in new[] { "a.txt", "b.txt", "c.txt" }) File.WriteAllText(Path.Combine(work, f), f);
            PlannedOperation Item(string from, string to) => new() { SourcePath = Path.Combine(work, from), SourceName = from, DestinationPath = Path.Combine(work, to), DestinationRelative = to, Status = PlanItemStatus.Ready };
            var exec = new OperationExecutor(journal);
            var done = exec.Execute(new DryRunPlan { RootFolder = work, Items = [Item("a.txt", @"2026\12\a.txt"), Item("b.txt", @"Ready\b.txt"), Item("c.txt", @"Kept\c.txt")] });
            Assert.Equal(3, done.CreatedFolders.Count);
            File.WriteAllText(Path.Combine(work, "Kept", "mine.txt"), "put here later");

            Assert.True(exec.Undo(done.BatchId).Undone);
            Assert.False(Directory.Exists(Path.Combine(work, "2026")));
            Assert.True(Directory.Exists(Path.Combine(work, "Ready"))); // was there before
            Assert.True(File.Exists(Path.Combine(work, "Kept", "mine.txt")));
        }
        finally { Directory.Delete(work, true); Directory.Delete(journal, true); }
    }

    [Theory]
    [InlineData("slug", "calisma-saatleri-ii")]
    [InlineData("lower", "çalışma saatleri ii")]
    [InlineData("upper", "ÇALIŞMA SAATLERI İI")]
    public void ChangeCase_HandlesTurkishLetters(string style, string expected)
    {
        string dir = Directory.CreateTempSubdirectory("fp-case").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "Çalışma Saatleri İI.txt"), "x");
            var item = Assert.Single(RuleEngine.BuildPlan(dir, [new() { Type = RuleType.ChangeCase, Param1 = style }]).Items);
            Assert.Equal(expected + ".txt", item.DestinationRelative);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ChangeCase_RenamesWhenOnlyTheLettersDiffer_AndUndoes()
    {
        string dir = Directory.CreateTempSubdirectory("fp-case").FullName, journals = Directory.CreateTempSubdirectory("fp-journal").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "photo.JPG"), "x");
            string Name() => Path.GetFileName(Assert.Single(Directory.GetFiles(dir)));
            var plan = RuleEngine.BuildPlan(dir.Replace('\\', '/'), [new() { Type = RuleType.ChangeCase, Param1 = "upper" }]);
            Assert.Equal((1, 0), (plan.ReadyCount, plan.ConflictCount));

            var exec = new OperationExecutor(journals);
            var done = exec.Execute(plan);
            Assert.Empty(done.Errors);
            Assert.Equal("PHOTO.JPG", Name());
            Assert.True(exec.Undo(done.BatchId).Undone);
            Assert.Equal("photo.JPG", Name());
        }
        finally { Directory.Delete(dir, true); Directory.Delete(journals, true); }
    }
}
