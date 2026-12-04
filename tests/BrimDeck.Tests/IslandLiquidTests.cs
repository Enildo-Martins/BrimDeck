using BrimDeck.Core.Notices;

internal static class IslandLiquidTests
{
    internal static void Run(Action<string, bool> check)
    {
        // The middle of a long capsule or notch must move as well as its ends.
        foreach (var form in new[] { IslandForm.Capsule, IslandForm.Notch })
        {
            var model = new IslandLiquid(form, 1340, 32);
            var middle = model.Outline.MinBy(point => Math.Abs(point.S - model.OutlineLength / 2));
            bool moves = Enumerable.Range(1, 60).Any(i => model.EdgeOut(middle.S, model.Settled * i / 60) > 0);
            check($"{form}: the ripple reaches the middle and has settled when drawing stops",
                moves && model.Outline.All(point => model.EdgeOut(point.S, model.Settled) == 0));
        }
        var still = new IslandLiquid(IslandForm.Capsule, 196, 32, liquid: false);
        check("Disabling liquid leaves the surface at rest", still.Settled == 0 && still.Outline.All(point => still.EdgeOut(point.S, .3) == 0));

        var line = new IslandLiquid(IslandForm.Line, 56, 4);
        var circles = new List<IslandLiquid.Circle>();
        var necks = new List<IslandLiquid.Neck>();
        line.LineDrops(line.Settled, circles, necks);
        check("The indicator sheds no drops after the alert settles", circles.Count == 0 && necks.Count == 0);
    }
}
