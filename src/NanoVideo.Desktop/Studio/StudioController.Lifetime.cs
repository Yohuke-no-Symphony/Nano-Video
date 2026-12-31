using Avalonia.Controls;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private long closingRevision;
    private Guid closingProjectId;
    private bool discardDraft;
    private bool saveBeforeClose;

    public Guid WindowId { get; } = Guid.NewGuid();
    public Guid ProjectId { get; private set; }
    public long Revision { get; private set; }
    public bool Modified => model.Modified;
    public bool HasDraft => code.HasUnappliedChanges || dragDocument is not null || HasRigDraft;
    public bool Closing => closing;
    internal bool HasPendingRefresh => pendingDocuments || pendingRefresh || pendingScripts;
    internal bool CanFinishClose => closing && closingProjectId == ProjectId && closingRevision == Revision &&
        (!HasDraft || discardDraft) && (!saveBeforeClose || !Modified);

    internal void MarkContentChanged() => Revision++;

    internal async Task SaveProjectAsync(Action<long>? beforeCommit = null, CancellationToken token = default)
    {
        if (File is null || HasDraft || pendingDocuments)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExternalChangesPending"));
        }
        var project = ProjectId;
        var baseRevision = Revision;
        long? published = null;
        await SaveAsync(null, flushCode: false, beforeCommit: () =>
        {
            if (HasDraft || ProjectId != project)
            {
                throw new InvalidOperationException(UiLanguage.Get("OpenProjectChanged"));
            }
            // SaveAsync checked the revision after variant sync. The caller must still check the original input revision.
            beforeCommit?.Invoke(baseRevision);
            published = Revision;
        }, token: token);
        if (Modified || published != Revision || project != ProjectId)
        {
            throw new InvalidOperationException(UiLanguage.Get("OpenProjectChanged"));
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (confirmed || !closing && !host.Exiting && !Modified && !HasDraft && !HasPendingWork())
        {
            SaveEditorWorkspace();
            return;
        }
        args.Cancel = true;
        if (!closing && !host.Exiting)
        {
            _ = RunAsync(() => RequestCloseAsync());
        }
    }

    internal async Task<bool> RequestCloseAsync(UnsavedPolicy policy = UnsavedPolicy.Ask)
    {
        if (!await PrepareCloseAsync(policy))
        {
            return false;
        }
        try
        {
            if (!await FinishClosePreparationAsync())
            {
                return false;
            }
            await CommitCloseAsync();
            return true;
        }
        finally
        {
            if (!confirmed)
            {
                CancelClose();
            }
        }
    }

    internal async Task<bool> PrepareCloseAsync(UnsavedPolicy policy, Window? owner = null)
    {
        if (closing)
        {
            return false;
        }
        if (!await PrepareRigCloseAsync(policy, owner ?? Window))
        {
            return false;
        }
        closing = true;
        closingRevision = Revision;
        closingProjectId = ProjectId;
        discardDraft = saveBeforeClose = false;
        owner ??= Window;
        var accepted = false;
        try
        {
            if (HasDraft)
            {
                if (policy != UnsavedPolicy.Ask || dragDocument is not null ||
                    await Choose(owner, UiLanguage.Get("Changes"), UiLanguage.Get("Leave"),
                        UiLanguage.Get("DropChanges"), UiLanguage.Get("ReturnEditor")) != 1)
                {
                    return false;
                }
                discardDraft = true;
            }
            if (Modified)
            {
                if (policy == UnsavedPolicy.Ask)
                {
                    policy = await Choose(owner, UiLanguage.Get("Unsaved"), UiLanguage.Format("SaveChanges", Document.Name),
                        UiLanguage.Get("Save"), UiLanguage.Get("Discard"), UiLanguage.Get("Cancel")) switch
                    {
                        1 => UnsavedPolicy.Save,
                        2 => UnsavedPolicy.Discard,
                        _ => UnsavedPolicy.Cancel
                    };
                }
                if (policy == UnsavedPolicy.Cancel)
                {
                    return false;
                }
                saveBeforeClose = policy == UnsavedPolicy.Save;
            }
            RestrictEditing(true);
            accepted = closingRevision == Revision && closingProjectId == ProjectId;
            return accepted;
        }
        finally
        {
            if (!accepted)
            {
                CancelClose();
            }
        }
    }

    internal async Task<bool> FinishClosePreparationAsync()
    {
        if (Operations.IsEditingRestricted)
        {
            await host.Tasks.FinishEditsAsync(Operations.Id);
        }
        if (closingRevision != Revision || closingProjectId != ProjectId)
        {
            return false;
        }
        if (saveBeforeClose && Modified)
        {
            await SaveAsync(null, flushCode: !discardDraft);
        }
        return CanFinishClose;
    }

    internal void CancelClose()
    {
        closingRigs.Clear();
        closing = false;
        RestrictEditing(Operations.IsEditingRestricted);
    }

    internal async Task CommitCloseAsync()
    {
        Window.IsEnabled = false;
        SequenceEditor.AudioView?.Clear();
        Operations.Close();
        await Operations.DrainAsync();
        confirmed = true;
        Window.Close();
    }
}
