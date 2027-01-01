using System.Globalization;
using BitMiracle.LibTiff.Classic;

namespace BarBQ.ImageDecoder.TiffImageDecoder;

// Client data of one open TIFF: the borrowed stream, and what LibTiff reported while working on it.
internal sealed class TiffClient(Stream stream, Action<string>? diagnostics)
{
    private string? _firstError;
    private string? _lastError;

    public Stream Stream { get; } = stream;
    public bool HasDiagnostics => diagnostics is not null;

    public void Error(string message)
    {
        _firstError ??= message;
        _lastError = message;
        diagnostics?.Invoke(message);
    }

    public void Warning(string message) => diagnostics?.Invoke(message);

    // The first error is usually the cause and the last one the consequence.
    public InvalidDataException Failure(string message) => new(
        _firstError is null ? message
        : _firstError == _lastError ? $"{message} {_firstError}"
        : $"{message} {_firstError}; {_lastError}");
}

// LibTiff.NET has one process-wide handler and prints to the console by default. This one picks out the messages of
// BarBQ's own TIFFs by their client data. Everything else goes to the handler that was set before, and so do BarBQ's
// messages when nobody asked for them.
internal sealed class TiffMessages : TiffErrorHandler
{
    private TiffErrorHandler? _previous;

    private TiffMessages()
    {
    }

    // Once per process, so a handler the host sets later (and may chain to this one) is never replaced. The errors are
    // then missing from BarBQ's exceptions unless that handler passes them on.
    public static void Install() => Installation.Run();

    public override void ErrorHandler(Tiff tif, string method, string format, params object[] args)
    {
        var client = Client(tif);
        client?.Error(Message(method, format, args));

        if (client is not { HasDiagnostics: true })
            _previous?.ErrorHandler(tif, method, format, args);
    }

    public override void ErrorHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args)
    {
        if (Client(tif) is not { HasDiagnostics: true })
            _previous?.ErrorHandlerExt(tif, clientData, method, format, args);
    }

    public override void WarningHandler(Tiff tif, string method, string format, params object[] args)
    {
        if (Client(tif) is { HasDiagnostics: true } client)
            client.Warning(Message(method, format, args));
        else
            _previous?.WarningHandler(tif, method, format, args);
    }

    public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args)
    {
        if (Client(tif) is not { HasDiagnostics: true })
            _previous?.WarningHandlerExt(tif, clientData, method, format, args);
    }

    private static TiffClient? Client(Tiff? tif) => tif?.Clientdata() as TiffClient;

    private static string Message(string? method, string format, object[]? args)
    {
        var text = args is { Length: > 0 } ? string.Format(CultureInfo.InvariantCulture, format, args) : format;
        return string.IsNullOrEmpty(method) ? text : $"{method}: {text}";
    }

    private static class Installation
    {
        static Installation()
        {
            var handler = new TiffMessages();
            handler._previous = Tiff.SetErrorHandler(handler);
        }

        public static void Run()
        {
        }
    }
}
