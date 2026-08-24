namespace WdaProductionClient;

public sealed class FastControlException : Exception
{
    public FastControlStatus? Status { get; }
    public FastControlException(string message, FastControlStatus? status = null, Exception? inner = null) : base(message, inner) => Status = status;
}
