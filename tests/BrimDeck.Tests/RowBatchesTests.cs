using BrimDeck.Core.Notices;

// Replacing a partly built list must prevent its queued rows from appearing in the new one.
internal static class RowBatchesTests
{
    internal static void Run(Action<string, bool> check)
    {
        var queue = new Queue<Action>();
        int[] rows = [1, 2, 3, 4];
        var oldRows = new List<int>();
        var old = new RowBatches<int>(rows, (_, row) => oldRows.Add(row), queue.Enqueue, 2);
        old.Start(1);
        check("The initial row is available before queued work runs", oldRows.SequenceEqual([1]));
        old.Cancel();

        var displayed = new List<int>();
        var current = new RowBatches<int>(rows, (_, row) => displayed.Add(row), queue.Enqueue, 2);
        current.Start(1);
        while (queue.TryDequeue(out var pass)) pass();
        check("A replacement list finishes in order without adding rows to the cancelled list",
            displayed.SequenceEqual(rows) && oldRows.SequenceEqual([1]));
    }
}
