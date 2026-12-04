using BrimDeck.Core;

internal static class PageSwitchFitTests
{
    internal static void Run(Action<string, bool> check)
    {
        const int pages = 8, normal = 28, minimum = 24, more = 40, padding = 4;
        double room = PageSwitchFit.Width(pages, false, minimum, more, padding);
        double fitted = PageSwitchFit.ButtonWidth(pages, room, normal, minimum, padding);
        check("Pages stay visible when narrowing their buttons gives enough room",
            fitted < normal && PageSwitchFit.Direct(pages, room, fitted, more, padding) == pages);
        room--;
        double width = PageSwitchFit.ButtonWidth(pages, room, normal, minimum, padding);
        int visible = PageSwitchFit.Direct(pages, room, width, more, padding);
        check("With less room the overflow menu fits beside the remaining pages",
            visible is > 0 and < pages && PageSwitchFit.Width(visible, true, width, more, padding) <= room);
        check("An empty switch has no direct pages", PageSwitchFit.Direct(0, 300, normal, more, padding) == 0);
    }
}
