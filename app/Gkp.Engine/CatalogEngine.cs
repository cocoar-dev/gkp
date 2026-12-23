using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gkp.Engine;

/// <summary>The request breaks a rule of the engine. The message says which.</summary>
public sealed class InvalidEngineRequestException(string message) : Exception(message);

/// <summary>The engine itself failed or does not fit this host.</summary>
public sealed class EngineFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The catalog rules in the native library. Every call is independent of the ones before, so one instance serves all threads.
/// </summary>
public sealed class CatalogEngine
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public CatalogEngine()
    {
        try
        {
            var abi = Native.GetAbiVersion();
            if (abi != Native.AbiVersion)
            {
                throw new EngineFailedException($"The engine has interface version {abi}, this host needs {Native.AbiVersion}.");
            }

            RulesVersion = Encoding.UTF8.GetString(Take(Native.GetRulesVersion()));
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new EngineFailedException("The engine library is missing or does not fit this system.", exception);
        }
    }

    /// <summary>The version of the rules, to store with the decisions they led to.</summary>
    public string RulesVersion { get; }

    /// <summary>The search keys of the texts, those of the first text first.</summary>
    public IReadOnlyList<string> Keys(params IEnumerable<string> texts) => Keys([[.. texts]])[0];

    public IReadOnlyList<IReadOnlyList<string>> Keys(IReadOnlyList<IReadOnlyList<string>> texts) =>
        [.. Call<Batch<KeysRequest>, Batch<KeysAnswer>>("keys", new([.. texts.Select(t => new KeysRequest(t))])).Items.Select(k => k.Keys)];

    /// <summary>What to ask an index for to get the candidates of a text.</summary>
    /// <param name="similar">How much of a text a candidate has to share for the index, from 0 to 1.</param>
    public TextQuery Query(string text, double similar) => Call<QueryRequest, TextQuery>("query", new(text, similar));

    public IReadOnlyList<MatchDecision> Match(IReadOnlyList<MatchRequest> requests) =>
        Call<Batch<MatchRequest>, Batch<MatchDecision>>("match", new(requests)).Items;

    /// <summary>Matches many records of one source with all places around them, one decision per record.</summary>
    public IReadOnlyList<MatchDecision> Match(AreaMatchRequest request) => Call<AreaMatchRequest, Batch<MatchDecision>>("match_area", request).Items;

    /// <summary>Which of the candidates a record is about when each of them names the identifier of the record.</summary>
    public IReadOnlyList<MatchDecision> Identify(IReadOnlyList<MatchRequest> requests) =>
        Call<Batch<MatchRequest>, Batch<MatchDecision>>("identify", new(requests)).Items;

    /// <summary>Which of the links of one source stand: of several records that fit one place only the closest.</summary>
    public IReadOnlyList<bool> Accept(IEnumerable<MatchEvidence> links) =>
        Call<Batch<Link>, Batch<bool>>("accept", new([.. links.Select(l => new Link(l.Id, l.Metres, l.Name, l.Reasons))])).Items;

    public IReadOnlyList<Judgement> Continuity(IReadOnlyList<ContinuityRequest> requests) =>
        Call<Batch<ContinuityRequest>, Batch<Judgement>>("continuity", new(requests)).Items;

    /// <summary>Whether two places with the same name are one that the catalog has twice.</summary>
    public IReadOnlyList<Judgement> Duplicate(IReadOnlyList<DuplicateRequest> requests) =>
        Call<Batch<DuplicateRequest>, Batch<Judgement>>("duplicate", new(requests)).Items;

    public IReadOnlyList<ResolvedPlace> Resolve(ResolveRequest request) =>
        Call<ResolveRequest, Batch<ResolvedPlace>>("resolve", request).Items;

    /// <summary>The names to find namesakes of each place by: its search keys without the town.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Called(IReadOnlyList<CalledRequest> requests) =>
        [.. Call<Batch<CalledRequest>, Batch<CalledAnswer>>("called", new(requests)).Items.Select(c => c.Names)];

    /// <summary>Why the position of each place may well be wrong, or null.</summary>
    public IReadOnlyList<PositionDoubt?> Doubt(IReadOnlyList<DoubtRequest> requests) => Call<Batch<DoubtRequest>, Batch<PositionDoubt?>>("doubt", new(requests)).Items;

    public HoursAnswer Hours(HoursRequest request) => Call<HoursRequest, HoursAnswer>("hours", request);

    /// <summary>Whether each place is open at a moment.</summary>
    public IReadOnlyList<Opening> Openings(IReadOnlyList<OpeningRequest> requests) => Call<Batch<OpeningRequest>, Batch<Opening>>("opening", new(requests)).Items;

    public IReadOnlyList<RankedCandidate> Rank(RankRequest request) => Call<RankRequest, Batch<RankedCandidate>>("rank", request).Items;

    private static TAnswer Call<TRequest, TAnswer>(string operation, TRequest request) =>
        JsonSerializer.Deserialize<TAnswer>(Call(operation, JsonSerializer.SerializeToUtf8Bytes(request, Json)), Json)
            ?? throw new EngineFailedException($"The engine gave no answer to '{operation}'.");

    internal static unsafe byte[] Call(string operation, ReadOnlySpan<byte> request)
    {
        var name = Encoding.UTF8.GetBytes(operation);
        int status;
        NativeBuffer output;
        fixed (byte* namePointer = name, requestPointer = request)
        {
            status = Native.Call(namePointer, (nuint)name.Length, requestPointer, (nuint)request.Length, out output);
        }

        var answer = Take(output);
        return status switch
        {
            Native.Ok => answer,
            Native.Invalid => throw new InvalidEngineRequestException(Encoding.UTF8.GetString(answer)),
            _ => throw new EngineFailedException($"'{operation}' failed: {Encoding.UTF8.GetString(answer)}"),
        };
    }

    /// <summary>Copies the bytes and gives the memory back, also when the copy fails.</summary>
    private static unsafe byte[] Take(NativeBuffer buffer)
    {
        try
        {
            return new ReadOnlySpan<byte>((void*)buffer.Data, checked((int)buffer.Length)).ToArray();
        }
        finally
        {
            Native.Free(buffer);
        }
    }

    private sealed record Batch<T>(IReadOnlyList<T> Items);

    private sealed record Link(string Place, double Metres, double Name, IReadOnlyList<string> Reasons);

    private sealed record KeysRequest(IReadOnlyList<string> Texts);

    private sealed record QueryRequest(string Text, double Similar);

    private sealed record KeysAnswer(IReadOnlyList<string> Keys);

    private sealed record CalledAnswer(IReadOnlyList<string> Names);
}
