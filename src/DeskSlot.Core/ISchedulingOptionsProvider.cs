namespace DeskSlot.Core;

/// <summary>The current scheduling rules; they can change while the app runs.</summary>
public interface ISchedulingOptionsProvider
{
    SchedulingOptions Current { get; }
}

public sealed class StaticSchedulingOptions : ISchedulingOptionsProvider
{
    public StaticSchedulingOptions(SchedulingOptions options) => Current = options;
    public SchedulingOptions Current { get; set; }
}
