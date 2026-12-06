using System.IO;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The energy the machine used day by day (EnergyLedger), kept in energy.json beside the settings: read at the start, written once a
// minute while new readings came in, and once more when the app ends.
internal static class EnergyStore
{
    public static EnergyLedger Ledger { get; private set; } = new();
    private static string? _path;
    private static DispatcherTimer? _timer;
    private static readonly object WriteGate = new();

    public static void Start(string folder, Dispatcher dispatcher)
    {
        _path = Path.Combine(folder, "energy.json");
        try { if (File.Exists(_path)) Ledger = EnergyLedger.FromJson(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex); }
        Ledger.Prune(DateOnly.FromDateTime(DateTime.Now));
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => { if (Ledger.Dirty) ThreadPool.QueueUserWorkItem(_ => Save()); };
        _timer.Start();
    }

    public static void Save()
    {
        if (_path is null) return;
        lock (WriteGate)
        {
            try
            {
                var text = Ledger.TakeForSave();
                var temporary = _path + ".tmp";
                File.WriteAllText(temporary, text);
                File.Move(temporary, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex); }
        }
    }

    public static void Finish()
    {
        _timer?.Stop();
        if (Ledger.Dirty) Save();
    }
}
