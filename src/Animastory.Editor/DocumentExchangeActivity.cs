using Bit.Bcrdt;

namespace Animastory;

// Observes document-content frames without changing or retaining their payloads.
public sealed class DocumentExchangeActivity
{
    private int uploads;
    private int downloads;
    public bool Uploading => Volatile.Read(ref uploads) > 0;
    public bool Downloading => Volatile.Read(ref downloads) > 0;
    public event Action? Changed;
    internal void Begin(bool upload)
    {
        if (upload) Interlocked.Increment(ref uploads); else Interlocked.Increment(ref downloads);
        Changed?.Invoke();
    }
    internal void End(bool upload)
    {
        if (upload) Interlocked.Decrement(ref uploads); else Interlocked.Decrement(ref downloads);
        Changed?.Invoke();
    }
}

public sealed class ObservedDocumentTransport : IBcrdtTransport
{
    private readonly IBcrdtTransport inner;
    private readonly DocumentExchangeActivity activity;
    public ObservedDocumentTransport(IBcrdtTransport inner, DocumentExchangeActivity activity)
    {
        this.inner = inner;
        this.activity = activity;
        inner.MessageReceived += Received;
    }
    public BcrdtTransportState State => inner.State;
    public string Description => inner.Description;
    public event Action<ReadOnlyMemory<byte>>? MessageReceived;
    public event Action<BcrdtTransportStateChange>? StateChanged
    {
        add => inner.StateChanged += value;
        remove => inner.StateChanged -= value;
    }
    private void Received(ReadOnlyMemory<byte> message)
    {
        var content = BcrdtSyncProtocol.IsWrite(message.Span);
        if (content) activity.Begin(false);
        try { MessageReceived?.Invoke(message); }
        finally { if (content) activity.End(false); }
    }
    public ValueTask ConnectAsync(CancellationToken cancellationToken) => inner.ConnectAsync(cancellationToken);
    public async ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        var content = State == BcrdtTransportState.Connected && BcrdtSyncProtocol.IsWrite(message.Span);
        if (content) activity.Begin(true);
        try { await inner.SendAsync(message, cancellationToken); }
        finally { if (content) activity.End(true); }
    }
    public ValueTask DisconnectAsync(CancellationToken cancellationToken) => inner.DisconnectAsync(cancellationToken);
    public async ValueTask DisposeAsync()
    {
        inner.MessageReceived -= Received;
        await inner.DisposeAsync();
    }
}

internal sealed class ObservedDocumentTransportFactory(IBcrdtTransportFactory inner, DocumentExchangeActivity activity) : IBcrdtTransportFactory
{
    public IBcrdtTransport Create(string documentId) => new ObservedDocumentTransport(inner.Create(documentId), activity);
}
