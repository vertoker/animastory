using Animastory;
using Bit.Bcrdt;

namespace Animastory.Tests;

public sealed class DocumentExchangeActivityTests
{
    [Fact]
    public async Task TracksOnlyContentDuringSendAndReceive()
    {
        var inner = new FakeTransport();
        var activity = new DocumentExchangeActivity();
        await using var transport = new ObservedDocumentTransport(inner, activity);
        var update = BcrdtSyncProtocol.EncodeDelta(BcrdtSyncMessageKind.Update, new byte[] { 1, 2 }, 1024)[0];
        var send = transport.SendAsync(update, CancellationToken.None).AsTask();
        Assert.True(activity.Uploading);
        Assert.False(activity.Downloading);
        inner.Release.TrySetResult();
        await send;
        Assert.False(activity.Uploading);

        var called = false;
        transport.MessageReceived += message => { called = true; Assert.Equal(BcrdtSyncProtocol.IsWrite(message.Span), activity.Downloading); };
        inner.Receive(update);
        Assert.True(called);
        Assert.False(activity.Downloading);
        called = false;
        transport.MessageReceived += _ => Assert.False(activity.Downloading);
        // Control messages do not start a document exchange.
        inner.Receive(BcrdtSyncProtocol.EncodePing());
        Assert.True(called);
        Assert.False(activity.Uploading);
    }

    private sealed class FakeTransport : IBcrdtTransport
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public BcrdtTransportState State => BcrdtTransportState.Connected;
        public string Description => "test";
        public event Action<ReadOnlyMemory<byte>>? MessageReceived;
#pragma warning disable CS0067
        public event Action<BcrdtTransportStateChange>? StateChanged;
#pragma warning restore CS0067
        public void Receive(byte[] message) => MessageReceived?.Invoke(message);
        public ValueTask ConnectAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask DisconnectAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public async ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken) => await Release.Task.WaitAsync(cancellationToken);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
