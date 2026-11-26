namespace Meta.Operations;

public enum OperationStatus
{
    NotStarted = 0,
    Preparing = 10,
    InProgress = 20,
    Success = 30,
    Failed = 40,
    Cancelled = 50
}
