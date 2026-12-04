using BrimDeck.Core;

internal static class PanelMotionTests
{
    public static void Run(Action<string, bool> check)
    {
        var turn = new MoveTurn();
        turn.Started(1000, 360, opening: true, 480, 300);
        check("Closing during an opening travels only the distance left to undo",
            turn.Turns(1150, false) && Math.Abs(turn.Share(1150, false, 340, 168, 200, 36) - .5) < 1e-9);
        check("Closing after the opening finishes uses a full transition",
            !turn.Turns(1400, false) && turn.Share(1400, false, 480, 300, 200, 36) == 1);
        turn.Started(2000, 360, opening: false, 200, 36);
        check("Relayout during a close carries on instead of restarting the close",
            turn.Carried(2100, false, 360) is > 0 and < 360 && turn.Carried(2400, false, 360) == 0);
        turn.Started(3000, 0, opening: true, 480, 300);
        check("Disabling animation leaves nothing to reverse", !turn.Turns(3000, false));

        var popup = new PopupPicture();
        bool takeBeforeEntrance = popup.Changed();
        bool takeAfterEntrance = popup.Enter();
        check("A popup refresh requested during entrance is delivered once it opens",
            !takeBeforeEntrance && takeAfterEntrance && !popup.Enter() && popup.Changed());

        var hover = new Eased(0, Eased.Hover);
        hover.Set(1, true, 100, Eased.Hover);
        double halfway = 100 + Eased.Hover / 2;
        double current = hover.At(halfway);
        hover.Set(0, true, halfway, Eased.HoverOut);
        check("A hover reversed mid-transition continues from the visible value and settles",
            current is > 0 and < 1 && Math.Abs(hover.At(halfway) - current) < 1e-9 && hover.At(halfway + 1) == 0);
        check("The opening spring starts at the collapsed position and settles at the expanded position",
            Curves.Bounce(0) == 0 && Curves.Bounce(.5) > 0 && Curves.Bounce(1) == 1);
    }
}
