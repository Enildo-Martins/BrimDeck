using System.Text.Json;
using BrimDeck.Core;

internal static class CoreMatrixTests
{
    internal static void Run(Action<string, bool> check)
    {
        var grid = CoreMatrix.Fit(31, 210, 42, 1.5, preferredColumns: 8);
        check("An uneven matrix fits the requested columns; each visible cell selects its own core",
            grid.Fits && grid.Columns == 8 && Enumerable.Range(0, 31).All(index =>
            {
                var (x, y) = grid.Origin(index);
                return x >= 0 && y >= 0 && x + grid.Cell <= 210 && y + grid.Cell <= 42
                    && grid.CellAt(x + grid.Cell / 2, y + grid.Cell / 2) == index;
            }) && grid.CellAt(-1, 0) == -1);

        // Regression #439: a narrow, tall tile used to leave most of its area empty.
        var tile = CoreMatrix.Fill(32, 260, 46, 1, preferredColumns: 8);
        check("The tile fills its height and width with the selected number of columns",
            tile.Fits && tile.Columns == 8 && tile.Width > 250 && tile.Height > 42);
        var overflow = CoreMatrix.Fit(512, 56, 14, 1, minPitch: 2);
        check("A crowded strip widens to keep every core accessible", !overflow.Fits && overflow.Width > 56 && overflow.Count == 512);
        check("Empty input produces an empty matrix and invalid dimensions keep the core count",
            CoreMatrix.Fit(0, 50, 50, 1) == MatrixGrid.Empty && CoreMatrix.Fit(8, double.NaN, -3, 0).Count == 8);
        check("Automatic display switches to a matrix on a crowded strip",
            !CompactMonitor.UsesMatrix(CoreDisplay.Auto, 8, 1) && CompactMonitor.UsesMatrix(CoreDisplay.Auto, 192, 1.5));

        var old = SettingsMigrations.Read("""{"AppVersion":"0.1.0"}""");
        var loaded = SettingsMigrations.Read("""{"AppVersion":"0.1.0","CoreMatrixColumns":16}""");
        var invalid = SettingsMigrations.Read("""{"AppVersion":"0.1.0","CoreMatrixColumns":65,"CoreDisplay":42}""");
        check("Older and invalid settings use auto mode, and a profile keeps explicit columns",
            old.CoreDisplay == CoreDisplay.Auto && old.CoreMatrixColumns == 0 && invalid.CoreDisplay == CoreDisplay.Auto
            && invalid.CoreMatrixColumns == 0 && loaded.CoreMatrixColumns == 16
            && Profiles.With(old, Profiles.Values(loaded)).CoreMatrixColumns == 16);
        var saved = new DeckSettings { CoreDisplay = CoreDisplay.Matrix };
        check("The selected display survives a settings round trip",
            JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(saved))?.CoreDisplay == CoreDisplay.Matrix);
    }
}
