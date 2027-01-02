namespace CodexMonitor;

internal sealed record SearchResult(long Revision, string Field, string Preview, bool Incomplete = false)
{
    internal bool Hit => Field.Length != 0;
    internal static SearchResult? Find(Job job, string query, string field, string text)
    {
        int at = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        int start = Math.Max(0, at - 40), end = Math.Min(text.Length, at + Math.Min(query.Length, 160) + 75);
        if (start > 0 && char.IsLowSurrogate(text[start])) start--;
        if (end < text.Length && char.IsLowSurrogate(text[end])) end++;
        return new(job.Revision, field, (start > 0 ? "…" : "") + text[start..end].Replace('\n', ' ') + (end < text.Length ? "…" : ""));
    }
}

public sealed partial class Dashboard
{
    Dictionary<string, SearchResult> hits = [];
    CancellationTokenSource? queryStop;
    bool rescan;
    int incompleteSearch;
    string cachedWord = "";
    internal SearchResult? Hit(Job j) => hits.GetValueOrDefault(j.Key);
    internal Job[] HistoryRows => Panes.TryGetValue("全部环境", out var pane) ? matches.Where(pane.Included).ToArray() : matches;

    void StopQuery()
    {
        queryStop?.Cancel();
        queryStop = null; rescan = false;
    }
    async Task Search(bool changed = false)
    {
        if (changed && searchDelay.IsEnabled) return;
        if (changed && queryStop != null) { rescan = true; return; }
        if (!changed) { StopQuery(); hits.Clear(); }
        using var stop = queryStop = new();
        try
        {
            do
            {
                rescan = false;
                await SearchSnapshot(changed, stop.Token);
                changed = true;
                if (rescan && !stop.IsCancellationRequested) await Dispatcher.Yield(DispatcherPriority.Background);
            } while (rescan && !stop.IsCancellationRequested && !closing);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { if (queryStop == stop) queryStop = null; }
    }
    async Task<SearchResult> Locate(Job j, string q, CancellationToken ct)
    {
        SearchResult? Find(string field, string text) => SearchResult.Find(j, q, field, text);
        var hit = Find("commandText", j.Command) ?? Find("hitOutput", j.Preview) ??
            Find("hitFolder", j.Dir) ?? Find("hitHost", Target(j)) ?? Find("hitSession", j.Session);
        if (hit != null) return hit;
        if (j.Parts.Count > 0 || j.StartEntry?.Link != null)
        {
            bool linked = j.StartEntry?.Link != null || j.Parts.Any(x => x.Link != null);
            if (linked && EngineIsRemote(j) && (!History || !Connection(j).Ok))
                return Find("hitOutput", string.Concat(j.Parts.Select(p => p.Data.Body))) ?? new(j.Revision,"","",true);
            var payload = linked ? await Engine.Load(j, ct) : await j.Load(_ => throw new InvalidOperationException(), ct);
            ct.ThrowIfCancellationRequested();
            return Find("commandText", payload.Command) ?? Find("hitOutput", payload.Text) ?? new(j.Revision,"","",payload.Incomplete);
        }
        return new(j.Revision,"","");
    }
}
