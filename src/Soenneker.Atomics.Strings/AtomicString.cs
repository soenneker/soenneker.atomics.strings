using System;
using System.Diagnostics.Contracts;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Soenneker.Atomics.Strings;

/// <summary>
/// A lock-free, thread-safe wrapper for atomically publishing and reading a <see cref="string"/> reference.
/// Useful for shared string state and one-time (or racing) initialization without locks.
/// </summary>
public sealed class AtomicString
{
    private string? _value;

    /// <summary>
    /// Returns the current value (may be null).
    /// </summary>
    /// <returns>The current value.</returns>
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string? Get() => Volatile.Read(ref _value);

    /// <summary>
    /// Returns the current value (may be null).
    /// </summary>
    [Pure]
    public string? Value
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Volatile.Read(ref _value);
    }

    /// <summary>
    /// Returns true when a non-null value has been published.
    /// </summary>
    [Pure]
    public bool HasValue
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Volatile.Read(ref _value) is not null;
    }

    /// <summary>
    /// Atomically sets the value and returns the previous value (may be null).
    /// </summary>
    /// <param name="value">Replacement value to store atomically.</param>
    /// <returns>The value that was stored before the atomic update.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string? Exchange(string? value) => Interlocked.Exchange(ref _value, value);

    /// <summary>
    /// Clears the value (sets to null) and returns the previous value (may be null).
    /// </summary>
    /// <returns>The value that was stored before the atomic update.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string? Clear() => Interlocked.Exchange(ref _value, null);

    /// <summary>
    /// Attempts to set the value only if the current value is null.
    /// Returns true if the caller won the race and published <paramref name="value"/>.
    /// </summary>
    /// <param name="value">Replacement value stored only when the expected value matches.</param>
    /// <returns>true if the requested update was applied; otherwise, false.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TrySet(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return Volatile.Read(ref _value) is null && Interlocked.CompareExchange(ref _value, value, null) is null;
    }

    /// <summary>
    /// Attempts to set the value only if the current value is null or empty.
    /// Returns true if the value was set by this call.
    /// </summary>
    /// <param name="value">Replacement value stored only when the expected value matches.</param>
    /// <returns>true if the requested update was applied; otherwise, false.</returns>
    public bool TrySetIfNullOrEmpty(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        string? existing = Volatile.Read(ref _value);
        while (string.IsNullOrEmpty(existing))
        {
            string? observed = Interlocked.CompareExchange(ref _value, value, existing);
            if (ReferenceEquals(observed, existing))
                return true;

            // A racing writer can switch between null and empty. Both remain eligible.
            existing = observed;
        }

        return false;
    }

    /// <summary>
    /// Atomically replaces the value if the current value reference equals <paramref name="comparand"/>.
    /// Returns the original value (may be null).
    /// </summary>
    /// <param name="value">Replacement value stored only when the expected value matches.</param>
    /// <param name="comparand">Expected current value required for the atomic replacement.</param>
    /// <returns>The value observed before the compare-and-exchange attempt.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string? CompareExchange(string? value, string? comparand) =>
        Interlocked.CompareExchange(ref _value, value, comparand);

    /// <summary>
    /// Atomically replaces the value if the current value reference equals <paramref name="comparand"/>.
    /// Returns true if the exchange occurred.
    /// </summary>
    /// <param name="value">Replacement value stored only when the expected value matches.</param>
    /// <param name="comparand">Expected current value required for the atomic replacement.</param>
    /// <returns>true if atomically replaces the value if the current value reference equals . Returns true if the exchange occurred; otherwise, false.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryCompareExchange(string? value, string? comparand) =>
        ReferenceEquals(Interlocked.CompareExchange(ref _value, value, comparand), comparand);

    /// <summary>
    /// Returns the current value if present; otherwise computes a value, publishes it (best-effort),
    /// and returns the published value.
    /// </summary>
    /// <param name="factory">Factory used to create a value when one is needed.</param>
    /// <returns>The current value.</returns>
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string GetOrAdd(Func<string> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        string? existing = Volatile.Read(ref _value);
        if (existing is not null)
            return existing;

        return GetOrAddSlow(factory);
    }

    /// <summary>
    /// Returns the current string or publishes a factory result using caller-supplied state, avoiding a capturing callback.
    /// Concurrent callers may invoke the factory more than once and receive the winner of the publication attempt.
    /// </summary>
    /// <typeparam name="TState">Factory state, which can be a stack-only type such as a span.</typeparam>
    /// <param name="state">State passed to the factory.</param>
    /// <param name="factory">Creates a non-null string when the value is absent.</param>
    /// <returns>The existing or published string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string GetOrAdd<TState>(TState state, Func<TState, string> factory)
        where TState : allows ref struct
    {
        ArgumentNullException.ThrowIfNull(factory);
        return Volatile.Read(ref _value) ?? GetOrAddSlow(state, factory);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string GetOrAddSlow<TState>(TState state, Func<TState, string> factory)
        where TState : allows ref struct
    {
        string? existing = Volatile.Read(ref _value);
        if (existing is not null)
            return existing;

        string created = factory(state) ?? throw new InvalidOperationException("AtomicString factory returned null.");
        return Interlocked.CompareExchange(ref _value, created, null) ?? created;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string GetOrAddSlow(Func<string> factory)
    {
        // Re-check under contention
        string? existing = Volatile.Read(ref _value);
        if (existing is not null)
            return existing;

        string created = factory() ?? throw new InvalidOperationException("AtomicString factory returned null.");

        // Publish (races fine); return the winner
        return Interlocked.CompareExchange(ref _value, created, null) ?? created;
    }
}
