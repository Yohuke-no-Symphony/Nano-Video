using System.Diagnostics;

namespace NanoVideo.Desktop;

internal sealed class ExportProgress(Stopwatch timer) : IProgress<double>
{
    private int previous = -1;

    public void Report(double value)
    {
        var percent = (int)(value * 100);
        if (percent > previous)
        {
            previous = percent;
            Console.Error.WriteLine($"{timer.Elapsed:hh\\:mm\\:ss}  {percent}%");
        }
    }
}
