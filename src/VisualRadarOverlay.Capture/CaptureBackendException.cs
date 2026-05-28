namespace VisualRadarOverlay.Capture;

internal class CaptureBackendException : Exception
{
    public CaptureBackendException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

internal sealed class CaptureBackendLostException : CaptureBackendException
{
    public CaptureBackendLostException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
