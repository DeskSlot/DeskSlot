namespace DeskSlot.Data.Backups;

/// <summary>Reminders: a run of the reminders never runs at the same time as a backup or a clean-up run.</summary>
public enum MaintenanceTask { Backup, Retention, Reminders }

/// <summary>
/// One gate for the daily backup and the clean-up task for the retention period: they never run at the
/// same time, and never two of the same. Whoever finds the gate taken does not wait but tries again later; the holder
/// says why (a backup, or the clean-up).
/// </summary>
public sealed class MaintenanceGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile int _holder = -1;

    /// <summary>The task that holds the gate now, or null.</summary>
    public MaintenanceTask? Holder => _holder < 0 ? null : (MaintenanceTask)_holder;

    public bool TryEnter(MaintenanceTask task)
    {
        if (!_gate.Wait(0)) return false;
        _holder = (int)task;
        return true;
    }

    public void Release()
    {
        _holder = -1;
        _gate.Release();
    }
}
