namespace H83Studio.Core.Hid;

/// <summary>
/// One KBStudio instance per keyboard: a named mutex per model (keyed by VID/PID), held while a session is open on
/// that keyboard. Windows hands every input report to every open handle, so two instances talking to the same
/// keyboard corrupt each other's replies; a second instance can still use the other keyboard.
/// A Mutex belongs to the thread that took it: take and release it on the same thread (the UI thread). If the
/// process dies the mutex is abandoned, and the next instance that asks gets it.
/// </summary>
public sealed class KeyboardLock : IDisposable
{
    private readonly Mutex _mutex;
    private bool _released;

    public string Name { get; }

    private KeyboardLock(Mutex mutex, string name)
    {
        _mutex = mutex;
        Name = name;
    }

    /// <summary>Lock name for a keyboard, e.g. <c>Local\KBStudio.Device.FFFE-001B</c> (per Windows session).</summary>
    public static string NameFor(ushort vendorId, ushort productId) => $@"Local\KBStudio.Device.{vendorId:X4}-{productId:X4}";

    public static string NameFor(SupportedKeyboard keyboard) => NameFor(keyboard.VendorId, keyboard.ProductId);

    /// <summary>Takes the lock of <paramref name="keyboard"/>, or returns null when another instance holds it.</summary>
    public static KeyboardLock? TryTake(SupportedKeyboard keyboard) => TryTake(NameFor(keyboard));

    public static KeyboardLock? TryTake(string name)
    {
        var mutex = new Mutex(false, name);
        bool owned;
        try { owned = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { owned = true; } // the previous holder crashed: the lock is ours now
        if (owned) return new KeyboardLock(mutex, name);
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (_released) return;
        _released = true;
        try { _mutex.ReleaseMutex(); }
        catch (ApplicationException) { } // released from another thread: Windows frees it when this process ends
        _mutex.Dispose();
    }
}
