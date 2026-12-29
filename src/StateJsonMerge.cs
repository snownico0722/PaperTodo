using System.Text.Json.Nodes;

namespace PaperTodo;

internal sealed record StateMergeConflict(
    string Path,
    bool BaselineExists, JsonNode? Baseline,
    bool PaperTodoExists, JsonNode? PaperTodo,
    bool ExternalExists, JsonNode? External,
    string Reason = "concurrent_change");

internal sealed record StateMergeResult(
    JsonObject State,
    IReadOnlyList<string> AppliedPaths,
    IReadOnlyList<StateMergeConflict> Conflicts);

/// <summary>Pure three-way merge. Paper/Todo identity is an id, never an array index.</summary>
internal static class StateJsonMerge
{
    private readonly record struct Value(bool Exists, JsonNode? Node)
    {
        public Value Copy() => new(Exists, Node?.DeepClone());
    }

    public static StateMergeResult Merge(JsonObject baseline, JsonObject memory, JsonObject external)
    {
        var applied = new List<string>();
        var conflicts = new List<StateMergeConflict>();
        var result = MergeValue(new(true, baseline), new(true, memory), new(true, external), "", applied, conflicts);
        return new((JsonObject)result.Node!, applied, conflicts);
    }

    private static bool Same(Value left, Value right) =>
        left.Exists == right.Exists && JsonNode.DeepEquals(left.Node, right.Node);

    private static Value Member(JsonObject value, string key) =>
        new(value.TryGetPropertyValue(key, out var node), node);

    private static readonly string[] QuickLaunchFields = ["linkedNoteId", "linkedPath", "linkedPathIsDirectory"];

    private static bool SameQuickLaunch(JsonObject left, JsonObject right) =>
        QuickLaunchFields.All(key => Same(Member(left, key), Member(right, key)));

    private static Value MergeValue(Value baseline, Value memory, Value external, string path,
        List<string> applied, List<StateMergeConflict> conflicts, bool todoItem = false)
    {
        if (Same(memory, external) || Same(baseline, external)) return memory.Copy();

        if (baseline.Node is JsonObject b && memory.Node is JsonObject m && external.Node is JsonObject e)
        {
            // One Todo has one quick-launch target. Record all differing target fields in
            // the paper's single conflict choice, including fields changed on only one side.
            var targetConflict = todoItem && !SameQuickLaunch(b, m) && !SameQuickLaunch(b, e) &&
                !SameQuickLaunch(m, e);
            var result = new JsonObject();
            foreach (var key in b.Select(x => x.Key).Concat(m.Select(x => x.Key)).Concat(e.Select(x => x.Key)).Distinct(StringComparer.Ordinal))
            {
                var original = Member(b, key);
                var local = Member(m, key);
                var incoming = Member(e, key);
                var field = JsonPath.FieldPath(path, key);
                Value value;
                if (todoItem && key is ("reminderAt" or "reminderTriggered"))
                    value = MergeReminderField(key, b, m, e, field, applied, conflicts);
                else if (targetConflict && QuickLaunchFields.Contains(key) && !Same(local, incoming))
                    value = RecordConflict(original, local, incoming, field, conflicts);
                else
                    value = MergeValue(original, local, incoming, field, applied, conflicts);
                if (value.Exists) result[key] = value.Node;
            }
            return new(true, result);
        }

        if ((path == "papers" || path.EndsWith("].items", StringComparison.Ordinal) ||
             path.EndsWith(".workspaceMaterials.layout.connections", StringComparison.Ordinal)) &&
            baseline.Node is JsonArray ba && memory.Node is JsonArray ma && external.Node is JsonArray ea)
        {
            return new(true, MergeEntities(ba, ma, ea, path, applied, conflicts));
        }

        if (Same(baseline, memory))
        {
            applied.Add(path);
            return external.Copy();
        }

        return RecordConflict(baseline, memory, external, path, conflicts);
    }

    private static bool SameReminderTime(Value left, Value right) =>
        Same(left, right) || left.Node is JsonValue leftDate && right.Node is JsonValue rightDate &&
        leftDate.TryGetValue<DateTimeOffset>(out var first) && rightDate.TryGetValue<DateTimeOffset>(out var second) &&
        first == second;

    private static Value MergeReminderField(string key, JsonObject baseline, JsonObject memory,
        JsonObject external, string path, List<string> applied, List<StateMergeConflict> conflicts)
    {
        var originalTime = Member(baseline, "reminderAt");
        var localTime = Member(memory, "reminderAt");
        var incomingTime = Member(external, "reminderAt");
        var original = Member(baseline, key);
        var local = Member(memory, key);
        var incoming = Member(external, key);

        if (SameReminderTime(localTime, incomingTime))
        {
            if (key == "reminderAt") return local.Copy();
            // Delivery of either copy counts for this occurrence. An older occurrence's
            // delivered flag cannot serve as the baseline for a newly agreed time.
            return MergeValue(SameReminderTime(originalTime, localTime) ? original : default,
                local, incoming, path, applied, conflicts);
        }

        // Only the side that scheduled the selected occurrence knows its delivery state.
        if (SameReminderTime(originalTime, incomingTime)) return local.Copy();
        if (SameReminderTime(originalTime, localTime))
        {
            if (!Same(local, incoming)) applied.Add(path);
            return incoming.Copy();
        }

        // Both sides rescheduled independently. Keep each side's time and delivery flag
        // together under the existing paper conflict choice.
        return Same(local, incoming) ? local.Copy() : RecordConflict(original, local, incoming, path, conflicts);
    }

    private static Value RecordConflict(Value baseline, Value memory, Value external, string path,
        List<StateMergeConflict> conflicts)
    {
        conflicts.Add(new(path, baseline.Exists, baseline.Node?.DeepClone(),
            memory.Exists, memory.Node?.DeepClone(), external.Exists, external.Node?.DeepClone()));
        return memory.Copy();
    }

    private static Dictionary<string, JsonNode?> Index(JsonArray array) =>
        array.ToDictionary(node => node!["id"]!.GetValue<string>(), node => node, StringComparer.Ordinal);

    // Todo order is an index derived from the item array, not a second editable property.
    // Compare the actual entity sequence below, then regenerate the persisted order values.
    private static Value WithoutDerivedTodoOrder(Value value)
    {
        if (value.Node is not JsonObject item) return value;
        var clone = (JsonObject)item.DeepClone();
        clone.Remove("order");
        return new(true, clone);
    }

    private static JsonArray MergeEntities(JsonArray baseline, JsonArray memory, JsonArray external,
        string path, List<string> applied, List<StateMergeConflict> conflicts)
    {
        var b = Index(baseline);
        var m = Index(memory);
        var e = Index(external);
        var todoItems = path.EndsWith("].items", StringComparison.Ordinal);
        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var id in b.Keys.Concat(m.Keys).Concat(e.Keys).Distinct(StringComparer.Ordinal))
        {
            Value baseValue = new(b.TryGetValue(id, out var bv), bv);
            Value memoryValue = new(m.TryGetValue(id, out var mv), mv);
            Value externalValue = new(e.TryGetValue(id, out var ev), ev);
            if (todoItems)
            {
                baseValue = WithoutDerivedTodoOrder(baseValue);
                memoryValue = WithoutDerivedTodoOrder(memoryValue);
                externalValue = WithoutDerivedTodoOrder(externalValue);
            }
            var value = MergeValue(baseValue, memoryValue, externalValue,
                JsonPath.EntityPath(path, id), applied, conflicts, todoItem: todoItems);
            if (value.Exists) values[id] = value.Node;
        }

        // Insertions/deletions are not reorders. Compare only surviving common identities.
        var common = b.Keys.Where(id => m.ContainsKey(id) && e.ContainsKey(id) && values.ContainsKey(id)).ToHashSet(StringComparer.Ordinal);
        var bo = b.Keys.Where(common.Contains).ToArray();
        var mo = m.Keys.Where(common.Contains).ToArray();
        var eo = e.Keys.Where(common.Contains).ToArray();
        var preferExternal = mo.SequenceEqual(bo) && !eo.SequenceEqual(bo);
        if (!mo.SequenceEqual(bo) && !eo.SequenceEqual(bo) && !mo.SequenceEqual(eo))
        {
            conflicts.Add(new($"{path}.$order", true, OrderNode(bo), true, OrderNode(mo), true, OrderNode(eo)));
        }
        else if (preferExternal) applied.Add($"{path}.$order");

        var order = (preferExternal ? e.Keys : m.Keys).Where(values.ContainsKey).ToList();
        AddMissingIdentities(order, m.Keys.Where(values.ContainsKey).ToArray());
        AddMissingIdentities(order, e.Keys.Where(values.ContainsKey).ToArray());
        var merged = new JsonArray(order.Select(id => values[id]).ToArray());
        if (todoItems)
        {
            for (var index = 0; index < merged.Count; index++)
                merged[index]!.AsObject()["order"] = index;
        }
        return merged;
    }

    private static JsonArray OrderNode(IEnumerable<string> ids) =>
        new(ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());

    internal static void AddMissingIdentities(List<string> result, IReadOnlyList<string> other)
    {
        if (other.Count == 0) return;
        var present = result.ToHashSet(StringComparer.Ordinal);
        if (other.All(present.Contains)) return;

        var order = new LinkedList<string>(result);
        var nodes = new Dictionary<string, LinkedListNode<string>>(StringComparer.Ordinal);
        for (var node = order.First; node != null; node = node.Next) nodes.Add(node.Value, node);
        for (var i = 0; i < other.Count; i++)
        {
            if (nodes.ContainsKey(other[i])) continue;
            LinkedListNode<string> inserted;
            if (i > 0)
            {
                // The preceding incoming ID already existed or was inserted on the last turn.
                inserted = order.AddAfter(nodes[other[i - 1]], other[i]);
            }
            else
            {
                LinkedListNode<string>? next = null;
                for (var j = 1; j < other.Count && next == null; j++) nodes.TryGetValue(other[j], out next);
                inserted = next == null ? order.AddLast(other[i]) : order.AddBefore(next, other[i]);
            }
            nodes.Add(other[i], inserted);
        }
        result.Clear();
        result.AddRange(order);
    }
}
