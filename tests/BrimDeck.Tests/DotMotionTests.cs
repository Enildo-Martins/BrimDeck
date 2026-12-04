using BrimDeck.Core;

internal static class DotMotionTests
{
    public static void Run(Action<string, bool> check)
    {
        check("The startup dot appears and settles before the panel opens",
            DotMotion.Boot(0).Opacity == 0 && DotMotion.Boot(DotMotion.BootLength) == DotPose.Rest);
        var first = DotMotion.MergeAt(0);
        var last = DotMotion.MergeAt(1);
        check("The shutdown dot sinks below its starting position", last.Depth > first.Depth);
    }
}
