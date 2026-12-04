using BrimDeck.Core;

internal static class CompactDragTests
{
    internal static void Run(Action<string, bool> check)
    {
        double[] rings = [12, 12, 12, 12];
        double[] readings = [48, 58, 52, 50];
        var previous = CompactSpacing.ShareFlowing(rings, 8, readings, 10, 0);
        bool smooth = true;
        for (int room = 1; room <= 360; room++)
        {
            var current = CompactSpacing.ShareFlowing(rings, 8, readings, 10, room);
            double used = current.First.Window + current.Second.Window;
            double old = previous.First.Window + previous.Second.Window;
            smooth &= used <= room && used >= old - 1e-9 && used - old <= 1 + 1e-9;
            previous = current;
        }
        check("Dragging slowly reveals the rings and readings without jumping an entire item", smooth);
        var flow = new RowFlow();
        flow.NoteChange(0);
        flow.NoteChange(.1);
        flow.Advance(.1, false, false);
        check("When animation is off, resizing takes effect immediately", flow.Value == 1);
        flow.Advance(.1 + RowFlow.Hold + .01, false, false);
        check("The row settles after resizing stops", flow.Value == 0 && !flow.Holding);
        check("Only an item cut by the viewport fades at its edge",
            CompactSpacing.CutFade([40, 30], 10, 40, 6) == 0 && CompactSpacing.CutFade([40, 30], 10, 53, 6) > 0);
    }
}
