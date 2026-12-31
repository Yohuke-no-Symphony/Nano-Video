using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Diagnostics;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly DispatcherTimer inheritanceTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private readonly SemaphoreSlim inheritanceGate = new(1, 1);
    private CancellationTokenSource? inheritanceCheck;
    private TimelineDocument[] checkedTimelines = [];
    private CompositionUpdate[] variantConflicts = [];
    private VariantRefreshFailure[] variantFailures = [];
    private bool restoringStructure;

    private void InitializeInheritance()
    {
        Opened += () =>
        {
            StopCheck();
            variantConflicts = [];
            variantFailures = [];
            checkedTimelines = [];
        };
        Window.Closed += (_, _) => StopCheck();
        Changed += () =>
        {
            StopCheck();
            if (!Document.Timelines.Any(t => t.Variant is not null))
            {
                checkedTimelines = [];
                variantConflicts = [];
                variantFailures = [];
                return;
            }
            var current = TimelineFiles.Capture(Document).Timelines;
            if (restoringStructure)
            {
                // Keep the selected baseline after undo until the source changes or the user requests a review.
                checkedTimelines = current;
                variantConflicts = [];
                variantFailures = [];
            }
            else if (!current.SequenceEqual(checkedTimelines))
            {
                inheritanceTimer.Start();
            }
        };
        inheritanceTimer.Tick += async (_, _) =>
        {
            if (ToolBusy || Operations.IsEditingRestricted || pendingDocuments || Window.OwnedWindows.Count > 0)
            {
                return;
            }
            inheritanceTimer.Stop();
            await RunAsync(() => RefreshVariantsAsync());
        };

        void StopCheck()
        {
            inheritanceTimer.Stop();
            inheritanceCheck?.Cancel();
        }
    }

    internal async Task<bool> RefreshVariantsAsync(bool force = false)
    {
        if (File is null || !Document.Timelines.Any(t => t.Variant is not null))
        {
            return false;
        }
        inheritanceTimer.Stop();
        await inheritanceGate.WaitAsync();
        try
        {
            if (closing || File is not { } file || !force &&
                TimelineFiles.Capture(file.Document).Timelines.SequenceEqual(checkedTimelines))
            {
                return false;
            }
            using var cancellation = new CancellationTokenSource();
            inheritanceCheck = cancellation;
            var token = cancellation.Token;
            var (refresh, retained) = await Task.Run(async () =>
            {
                var versions = new ProjectVersions(file).ProtectedVersions();
                return (await CompositionVariants.RefreshAsync(file, token), versions);
            }, token);
            if (File != file || closing || token.IsCancellationRequested)
            {
                return false;
            }
            inheritanceCheck = null;
            checkedTimelines = TimelineFiles.Capture(refresh.Document).Timelines;
            variantConflicts = refresh.Conflicts;
            variantFailures = refresh.Failures;
            if (refresh.Updated.Length != 0)
            {
                var scope = projectScope;
                ApplyStructure(TimelineFiles.Capture(file.Document), refresh.Document, "VariantUpdateAction", retained: retained);
                projectScope = scope;
                UpdateHistoryLabels();
                LogEditorMessage("Info", "Composition", UiLanguage.Format("VariantUpdates", refresh.Updated.Length));
                return true;
            }
            else
            {
                QueueInspection();
            }
        }
        catch (OperationCanceledException) when (inheritanceCheck?.IsCancellationRequested == true)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // An unreadable version store must allow unrelated compositions to be edited, saved and exported.
            variantFailures = Document.Timelines.Where(t => t.Variant is not null)
                .Select(t => new VariantRefreshFailure(t.Id, error.Message)).ToArray();
            QueueInspection();
        }
        finally
        {
            inheritanceCheck = null;
            inheritanceGate.Release();
        }
        return false;
    }

    private IEnumerable<ConsoleEntry> VariantIssues(ProjectDocument document)
    {
        foreach (var review in variantConflicts)
        {
            yield return new("Warning", "Composition", UiLanguage.Format("VariantProblem", review.Current.Name,
                review.Conflicts.Length, review.AffectedTimelineIds.Length), review.Current.Path, TimelineId: review.VariantId);
        }
        foreach (var failure in variantFailures)
        {
            if (document.Timelines.FirstOrDefault(t => t.Id == failure.VariantId) is { } target)
            {
                yield return new("Error", "Composition", UiLanguage.Format("VariantFailure", target.Name, failure.Message),
                    target.Path, TimelineId: target.Id);
            }
        }
        foreach (var current in document.Timelines.Where(t => t.Variant?.Unmatched.Length > 0))
        {
            yield return new("Info", "Composition", UiLanguage.Format("VariantPendingEdits", current.Name,
                current.Variant!.Unmatched.Length), current.Path, TimelineId: current.Id);
        }
    }
}
