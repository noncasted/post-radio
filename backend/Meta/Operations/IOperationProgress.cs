using Internal;

namespace Meta.Operations;

// Progress of a long operation (benchmark run, playlist or song import) shown by the console
// (moved from the framework in 0.7.0).
public interface IOperationProgress
{
    DateTime StartTime { get; }
    DateTime EndTime { get; }

    IViewableProperty<float> Progress { get; }
    IViewableProperty<OperationStatus> Status { get; }
    IViewableProperty<string> Message { get; }

    void SetProgress(float progress);
    void Log(string message);
    void SetStatus(OperationStatus status);
}
