namespace NanoVideo.Application.Tasks;

/// <summary>跟踪多个工作台窗口共享的业务任务。</summary>
public interface IStudioTaskService
{
    // 进度可由后台线程上报，界面订阅者负责切换线程。
    event EventHandler? Changed;

    int MaximumConcurrentTasks { get; set; }

    StudioTaskHandle Submit(StudioTask task);
    StudioTaskHandle<T> Submit<T>(StudioTask<T> task);
    IReadOnlyList<StudioTaskSnapshot> GetSnapshots();
    bool RequestCancel(Guid id);
    void ClearHistory();

    /// <summary>限制编辑的任务从排队开始到清理完成前都占用所属窗口。</summary>
    bool IsEditingRestricted(Guid scopeId);

    /// <summary>关闭确认前停止可取消的编辑并等待写入结束，保留仍在运行的预览和导出。</summary>
    Task FinishEditsAsync(Guid scopeId);

    void CancelScope(Guid scopeId);
    Task DrainScopeAsync(Guid scopeId, CancellationToken cancellationToken = default);

    /// <summary>等待当前已提交的任务结束清理。取消等待不影响正在运行的任务。</summary>
    Task DrainAsync(CancellationToken cancellationToken = default);
}
