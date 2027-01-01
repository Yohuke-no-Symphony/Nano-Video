namespace NanoVideo.Desktop.Ui.Tests;

internal sealed class PublishedMcpSignals(string directory, CancellationToken token)
{
    public void Complete(string stage) => File.WriteAllText(Path.Combine(directory, stage), "");

    public async Task AwaitAsync(string stage)
    {
        var error = Path.Combine(directory, "error.txt");
        var path = Path.Combine(directory, stage);
        while (!File.Exists(path))
        {
            if (File.Exists(error))
            {
                throw new InvalidOperationException(await File.ReadAllTextAsync(error, token));
            }
            token.ThrowIfCancellationRequested();
            await Task.Delay(40, token);
        }
    }
}
