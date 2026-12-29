namespace KaloZip.Core;

/// <summary>
/// An archive operation failed with a message that is safe and friendly to show to end users.
/// </summary>
public sealed class ArchiveException : Exception
{
    public ArchiveException(string message) : base(message)
    {
    }

    public ArchiveException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
