using System;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Atomics.Strings.Tests;

public sealed class StringRegressionTests
{
    [Test]
    public async Task Span_state_is_only_materialized_once()
    {
        var value = new AtomicString();
        string first = value.GetOrAdd("prefix-data".AsSpan(7), static slice => slice.ToString());
        string cached = value.GetOrAdd("ignored".AsSpan(), static _ => throw new InvalidOperationException());
        await Assert.That(first).IsEqualTo("data");
        await Assert.That(cached).IsSameReferenceAs(first);
    }

    [Test]
    public async Task Publication_distinguishes_null_empty_and_occupied_slots()
    {
        var value = new AtomicString();
        await Assert.That(value.TrySet("")).IsTrue();
        await Assert.That(value.TrySet("blocked")).IsFalse();
        await Assert.That(value.TrySetIfNullOrEmpty("first")).IsTrue();
        await Assert.That(value.TrySetIfNullOrEmpty("blocked")).IsFalse();
        await Assert.That(value.Clear()).IsEqualTo("first");
        await Assert.That(value.TrySetIfNullOrEmpty("second")).IsTrue();
        await Assert.That(value.Value).IsEqualTo("second");
        await Assert.That(() => value.TrySet(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async ValueTask Clear_races_never_make_publication_return_null(CancellationToken cancellationToken)
    {
        var value = new AtomicString();
        int stop = 0, nulls = 0;
        Task clear = Task.Run(() =>
        {
            while (Volatile.Read(ref stop) == 0)
                value.Clear();
        }, cancellationToken: cancellationToken);
        try
        {
            for (int i = 0; i < 100000; i++)
            {
                if (value.GetOrAdd(static () => "published") is null)
                    nulls++;
            }
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            await clear.WaitAsync(TimeSpan.FromSeconds(5));
        }
        await Assert.That(nulls).IsEqualTo(0);
    }

    [Test]
    public async ValueTask State_factory_is_used_only_when_absent(CancellationToken cancellationToken)
    {
        var value = new AtomicString();
        await Assert.That(value.GetOrAdd("first", static state => state)).IsEqualTo("first");
        await Assert.That(value.GetOrAdd("second", static state => state)).IsEqualTo("first");
        value.Clear();
        await Assert.That(value.GetOrAdd("second", static state => state)).IsEqualTo("second");
        await Assert.That(() => value.GetOrAdd(0, (Func<int, string>)null!)).Throws<ArgumentNullException>();
        value.Clear();
        await Assert.That(() => value.GetOrAdd(0, static _ => (string)null!)).Throws<InvalidOperationException>();
    }
}
