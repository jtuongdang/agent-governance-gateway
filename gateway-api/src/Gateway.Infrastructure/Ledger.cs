using Gateway.Domain;
using Gateway.Application;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Data;
namespace Gateway.Infrastructure;
public sealed partial class Store
{
    static readonly SemaphoreSlim VerifyGate = new(1, 1);
    static string Folder => Env("LAB_DIR");
    static string Anchor => Path.Combine(Folder, "witness.log");
    static string Alarm => Path.Combine(Folder, "broken");
    public static void Healthy()
    {
        if (Exists(Alarm)) throw new Fault(503, "LEDGER_BROKEN");
    }
    // An alarm that cannot be written is lost, so readiness also needs write access.
    public static void Ready()
    {
        Healthy();
        try
        {
            using var probe = new FileStream(Path.Combine(Folder, ".probe-" + Guid.NewGuid().ToString("N")),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new Fault(503, "WITNESS_UNAVAILABLE"); }
    }
    // File.Exists reports false when the folder is missing or unreadable, which would hide the alarm.
    static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) when (Directory.Exists(Folder)) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new Fault(503, "WITNESS_UNAVAILABLE"); }
    }
    public async Task<Reply> TraceEvents(Call c, Guid trace, Dictionary<string, string> query)
    {
        c.Who.Need("audit.read");
        var page = new Page(query, c.Who);
        var rows = await Logs.AsNoTracking().Where(e => e.trace_id == trace).OrderBy(e => e.seq).Skip(page.Skip).Take(page.Limit + 1).ToListAsync();
        return new(200, new
        {
            items = rows.Take(page.Limit).Select(x => new
            {
                seq = x.seq.ToString(),
                x.occurred_at,
                x.trace_id,
                x.actor_type,
                x.actor_id,
                x.event_type,
                event_data = Parse(x.event_data),
                x.entry_hash,
                x.prev_hash
            }),
            next_cursor = page.Next(rows.Count)
        });
    }
    public async Task<Reply> Verify(Actor? actor)
    {
        actor?.Need("audit.verify");
        if (!await VerifyGate.WaitAsync(0)) throw new Fault(429, "VERIFICATION_BUSY");
        try
        {
            Directory.CreateDirectory(Folder);
            await using var tx = await Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            var head = await Database.SqlQueryRaw<long>("SELECT seq AS \"Value\" FROM ledger_heads").SingleAsync();
            long n = 0, anchored = 0;
            string hash = new string('0', 64), anchorHash = hash;
            Reply Answer(string status, string? reason, long? bad = null)
            {
                if (status == "BROKEN") File.WriteAllText(Alarm, reason);
                return new(200, new
                {
                    status,
                    verified_through = n.ToString(),
                    anchored_through = anchored.ToString(),
                    snapshot_head = head.ToString(),
                    unchecked_tail_count = bad == null ? (long?)(head - anchored) : null,
                    first_bad_seq = bad?.ToString(),
                    reason_code = reason,
                    checked_at = DateTime.UtcNow
                });
            }
            if (Exists(Anchor))
            {
                string[] fields = (File.ReadLines(Anchor).LastOrDefault() ?? "").Split(' ');
                if (fields.Length != 3 || !long.TryParse(fields[0], out anchored) || !Canon.Same(fields[2], Canon.Mac(Env("MAC_SECRET"), "witness1:" + fields[0] + " " + fields[1])))
                    return Answer("BROKEN", "INVALID_CHECKPOINT", 0);
                anchorHash = fields[1];
            }
            if (head < anchored) return Answer("BROKEN", "TRUNCATED", head + 1);
            await foreach (var e in Logs.AsNoTracking().OrderBy(e => e.seq).AsAsyncEnumerable())
            {
                if (e.seq != n + 1) return Answer("BROKEN", "SEQ_GAP", n + 1);
                string json;
                try { json = Envelope(e); } catch (Exception ex) when (ex is JsonException or Fault) { return Answer("BROKEN", "BAD_EVENT", e.seq); }
                if (e.prev_hash != hash || e.canonical_event_json != json || Canon.Link(hash, json) != e.entry_hash) return Answer("BROKEN", "HASH_MISMATCH", e.seq);
                if (e.seq == anchored && anchorHash != e.entry_hash) return Answer("BROKEN", "CHECKPOINT_MISMATCH", e.seq);
                n++; hash = e.entry_hash;
            }
            if (head != n || hash != await Database.SqlQueryRaw<string>("SELECT hash AS \"Value\" FROM ledger_heads").SingleAsync())
                return Answer("BROKEN", "HEAD_MISMATCH", n + 1);
            if (actor == null && n > anchored)
            {
                var record = n + " " + hash;
                await File.AppendAllTextAsync(Anchor, record + " " + Canon.Mac(Env("MAC_SECRET"), "witness1:" + record) + "\n");
                anchored = n;
            }
            return anchored == 0 ? Answer("UNANCHORED", "NO_WITNESS") : n == anchored ? Answer("VERIFIED", null) : Answer("PARTIAL", "UNANCHORED_TAIL");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new Fault(503, "WITNESS_UNAVAILABLE"); }
        finally { VerifyGate.Release(); }
    }
    public async Task Maintenance()
    {
        var now = await Now();
        await Usages.Where(u => u.purge_at < now && u.response_ciphertext != null).ExecuteUpdateAsync(s => s.SetProperty(u => u.response_ciphertext, (string?)null));
        var pending = await Usages.Where(u => u.created_at < now.AddMinutes(-1) && (u.status == "RESERVED" || u.status == "SENT")).OrderBy(u => u.created_at).Take(30).ToListAsync();
        foreach (var u in pending)
        {
            await using var tx = await Database.BeginTransactionAsync();
            await Lock("agent:" + u.agent_id);
            u.status = u.status == "RESERVED" ? "RELEASED" : "UNKNOWN";
            await Audit(u.trace_id, "LLM_" + u.status, new { u.usage_id });
            await tx.CommitAsync();
        }
        ChangeTracker.Clear();
    }
}
