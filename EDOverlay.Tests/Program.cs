global using System.IO;
global using System.Diagnostics;
using EDOverlay.Core;
using EDOverlay.Vision;
using System.Windows.Media.Imaging;

namespace EDOverlay.Tests;

// The default run is offline and does not read a player's files, game window or clipboard.
// Additional tests can be run with consenting local inputs. See README.md.
internal static partial class Program
{
    private static int checks;
    private static void Check(bool success, string description)
    {
        if (!success) throw new InvalidOperationException(description);
        checks++;
    }

    private static BitmapFrame Bitmap(string path)
    {
        using var s = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return decoder.Frames[0];
    }
    private static Pixels Image(string path) => Pixels.FromBitmap(Bitmap(path));

    private static void Journal(string directory)
    {
        var reader = new JournalTail(directory);
        var sw = Stopwatch.StartNew();
        reader.Poll();
        var g = reader.Game;
        Console.WriteLine($"Journal {sw.ElapsedMilliseconds} ms, invalid={reader.InvalidLines}, carriers={g.Carriers.Count}, active={g.Missions.Length}, ready={g.Missions.Count(m => m.Ready)}, here={g.Missions.Count(m => m.IsHere(g))}, unknown={g.UnknownMining}/{g.UnknownMassacre}, docked={g.Docked}");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case []: CoreTests(); break;
                case ["journal"]: Journal(JournalTail.DefaultFolder()); break;
                case ["journal", var journals]: Journal(journals); break;
                case ["capture"]: return CaptureTest();
                case ["window", var dir, ..]: return WindowTest(Path.GetFullPath(dir), args.ElementAtOrDefault(2));
                case ["replay", var folder]: Replay(folder); break;
                case ["layout", var examples]: LayoutTests(examples); break;
                case ["scroll", var video, ..] when args.Length <= 3:
                    ScrollTest(video, args.ElementAtOrDefault(2) ?? "play").GetAwaiter().GetResult();
                    break;
                default:
                    Console.Error.WriteLine("Expected no arguments, journal [dir], window output [stock-image], capture, layout dir, replay dir or scroll video [full]");
                    return 2;
            }
            if (checks > 0) Console.WriteLine($"Passed {checks} checks.");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }
}
