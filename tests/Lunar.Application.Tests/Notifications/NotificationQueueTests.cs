using Lunar.Application.Notifications;
using Xunit;

namespace Lunar.Application.Tests.Notifications;

// BE-63: who waits for the island, in which order and how long, and what is made of the text an app sends.
public sealed class NotificationQueueTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly NotificationQueue _queue;

    public NotificationQueueTests() => _queue = new NotificationQueue(_clock);

    private static AppNotification Item(uint id) => new(id, "App", "App", "Title", "Body", null, default);

    [Fact]
    public void TheyComeOutInTheOrderTheyWentIn()
    {
        Assert.Null(_queue.Take());
        for (uint id = 1; id <= 3; id++)
            _queue.Add(Item(id));

        Assert.Equal(3, _queue.Count);
        for (uint id = 1; id <= 3; id++)
            Assert.Equal(id, _queue.Take()!.Id);
        Assert.Null(_queue.Take());
    }

    [Fact]
    public void AboveTheLimitTheOldestGoes()
    {
        for (uint id = 1; id <= NotificationQueue.MaxCount + 2; id++)
            _queue.Add(Item(id));

        Assert.Equal(NotificationQueue.MaxCount, _queue.Count);
        Assert.Equal(3u, _queue.Take()!.Id);
    }

    [Fact]
    public void WhatWaitedTooLongIsSkipped()
    {
        _queue.Add(Item(1));
        _clock.Now += TimeSpan.FromMinutes(2);
        _queue.Add(Item(2));
        _clock.Now += NotificationQueue.MaxWait - TimeSpan.FromMinutes(2);
        Assert.Equal(2, _queue.Count); // exactly the limit still counts

        _clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(1, _queue.Count);
        Assert.Equal(2u, _queue.Take()!.Id);

        _queue.Add(Item(3));
        _clock.Now += TimeSpan.FromHours(1);
        Assert.Null(_queue.Take());
    }

    [Fact]
    public void ClearingDropsAll()
    {
        _queue.Add(Item(1));
        _queue.Clear();
        Assert.Equal(0, _queue.Count);
        Assert.Null(_queue.Take());
    }

    [Fact]
    public void ANotificationNeverPrintsWhatItSays()
    {
        var text = new AppNotification(7, "Chat.App", "Chat", "Someone", "A secret", null, default).ToString();
        Assert.Equal("AppNotification", text);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("  \r\n ", "")]
    [InlineData("One\r\ntwo\tx", "One two x")]
    [InlineData("  a   b  ", "a b")]
    [InlineData("a\u0007b\u202Ec\u2068d\u2069", "abcd")]
    [InlineData("1234567890", "1234567890")]
    [InlineData("12345678901", "123456789\u2026")]
    [InlineData("12345678 abcdef", "12345678\u2026")]
    public void TextBecomesOneLimitedLine(string? text, string expected) => Assert.Equal(expected, NotificationText.Clean(text, 10));

    [Fact]
    public void AnEmojiIsNeverCutInHalf()
    {
        var clean = NotificationText.Clean("12345678\U0001F600\U0001F600", 10);
        Assert.Equal("12345678\u2026", clean);
    }
}
