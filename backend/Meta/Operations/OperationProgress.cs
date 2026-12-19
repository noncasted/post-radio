using Internal;

namespace Meta.Operations;

// Written from the threads of a run, read by the console. The lock guards the values only: the properties are set
// outside it, so a subscriber that throws or calls back cannot hang the next write.
public class OperationProgress : IOperationProgress
{
    private readonly Lock _lock = new();
    private readonly ViewableProperty<string> _message = new(string.Empty);
    private readonly ViewableProperty<float> _progress = new(0);
    private readonly ViewableProperty<OperationStatus> _status = new(OperationStatus.NotStarted);

    public DateTime StartTime { get; private set; }
    public DateTime EndTime { get; private set; }

    public IViewableProperty<float> Progress => _progress;
    public IViewableProperty<OperationStatus> Status => _status;
    public IViewableProperty<string> Message => _message;

    public void SetProgress(float progress)
    {
        _progress.Set(progress);
    }

    public void Log(string message)
    {
        _message.Set(message);
    }

    public void SetStatus(OperationStatus status)
    {
        lock (_lock)
        {
            if (status == OperationStatus.Preparing)
                StartTime = DateTime.UtcNow;

            if (status is OperationStatus.Success or OperationStatus.Failed or OperationStatus.Cancelled)
                EndTime = DateTime.UtcNow;
        }

        _status.Set(status);
    }
}
