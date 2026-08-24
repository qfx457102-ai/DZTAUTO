namespace WdaProductionClient;

public sealed class AfcTransportException : IOException
{
    public string Operation { get; }
    public int NativeCode { get; }

    public AfcTransportException(string operation, int nativeCode, string? detail = null, Exception? inner = null)
        : base($"{operation} failed (native={nativeCode}){(string.IsNullOrWhiteSpace(detail) ? string.Empty : $": {detail}")}", inner)
    {
        Operation = operation;
        NativeCode = nativeCode;
    }
}
