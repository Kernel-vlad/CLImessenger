namespace CliMessenger.Protocol;

public sealed class HandshakeException : Exception
{
    public HandshakeException(string message) : base(message)
    {
    }

    public HandshakeException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
