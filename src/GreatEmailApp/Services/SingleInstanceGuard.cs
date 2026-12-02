// FILE: src/GreatEmailApp/Services/SingleInstanceGuard.cs
// Created: 2026-12-02 | Revised: 2026-12-02 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Single-instance guard (rulebook §8 KI-1, roadmap P2-1f).
//
// Two app processes share %LOCALAPPDATA%\GreatEmailApp\ — both ran rules on new
// INBOX mail (double moves) and kept separate marked-mail caches. The first
// process owns a named mutex for its lifetime; a later launch finds it taken,
// signals a named event so the first process brings its window forward, and
// exits before any service starts.
//
// NOTE: the names are deliberately NOT tied to the exe path or build flavour.
// The installed release and the dev Debug build write to the same state dir,
// so they must also share the guard (preflight Step 0.1).
// NOTE: "Local\" = per Windows logon session, so another signed-in user on the
// same PC keeps their own instance.
// NOTE: if the owner crashes, Windows destroys the mutex with the process, so
// the next launch is never locked out.

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace GreatEmailApp.Services;

public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\GreatEmailApp.SingleInstance";
    private const string ActivateEventName = @"Local\GreatEmailApp.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activateEvent;
    private RegisteredWaitHandle? _registration;
    private bool _disposed;

    /// <summary>True when this process owns the guard (it is the first instance).</summary>
    public bool IsFirstInstance { get; }

    public SingleInstanceGuard()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        IsFirstInstance = createdNew;
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
    }

    /// <summary>
    /// First instance only: invoke <paramref name="onActivate"/> (on a
    /// thread-pool thread) every time a later launch asks to be brought forward.
    /// </summary>
    public void ListenForActivation(Action onActivate)
    {
        if (!IsFirstInstance || _registration is not null) return;
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => { try { onActivate(); } catch { /* never crash the owner over a focus request */ } },
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);
    }

    /// <summary>
    /// Later launches only: let the running instance take the foreground, then
    /// signal it. This process is the foreground one (the user just clicked
    /// it), so it may hand that right on — otherwise Windows' focus-stealing
    /// prevention would only flash the existing window's taskbar button.
    /// </summary>
    public void SignalFirstInstance()
    {
        if (IsFirstInstance) return;
        AllowSetForegroundWindow(ASFW_ANY);
        _activateEvent.Set();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _registration?.Unregister(null);
        if (IsFirstInstance)
        {
            try { _mutex.ReleaseMutex(); }
            catch (ApplicationException) { /* released from a different thread — process exit frees it anyway */ }
        }
        _mutex.Dispose();
        _activateEvent.Dispose();
    }

    private const int ASFW_ANY = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);
}
