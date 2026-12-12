using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Requests;

/// <summary>A successful response, its metadata and the exchange that got it.</summary>
internal sealed class Outcome
{
    internal Outcome(Reply reply, ResponseMeta meta, Exchange exchange)
    {
        Reply = reply;
        Meta = meta;
        Exchange = exchange;
    }

    internal Reply Reply { get; }

    internal ResponseMeta Meta { get; }

    internal Exchange Exchange { get; }
}
