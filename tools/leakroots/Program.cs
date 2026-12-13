using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Diagnostics.Runtime;

// leakroots <pid> [type] [max paths]: every live instance of the type (by default the panel each page lays its cards in,
// one per page) and the chain of references from a GC root to it, grouped by the types along the chain.
int pid = int.Parse(args[0]);
string type = args.Length > 1 ? args[1] : "GimzzyLauncher.Masonry";
int max = args.Length > 2 ? int.Parse(args[2]) : 12;

using var target = DataTarget.AttachToProcess(pid, suspend: true);
using var runtime = target.ClrVersions[0].CreateRuntime();
var heap = runtime.Heap;
var found = heap.EnumerateObjects().Where(o => o.Type?.Name == type).Select(o => o.Address).ToList();
Console.WriteLine($"radici: {found.Count} istanze di {type}");
if (found.Count == 0) return;

// one path for each instance: a single search over all of them stops at the first one any root reaches
var chains = new Dictionary<string, int>();
foreach (var addr in found)
{
    var gcroot = new GCRoot(heap, new[] { addr });
    foreach (var (root, path) in gcroot.EnumerateRootPaths())
    {
        var types = new List<string> { root.RootKind + ":" + (heap.GetObjectType(root.Object)?.Name ?? "?") };
        for (var link = path; link != null; link = link.Next)
            types.Add(heap.GetObjectType(link.Object)?.Name ?? "?");
        // the Dispatcher's own plumbing is the same for every chain: start from the first object of the launcher
        int from = types.FindIndex(t => t.StartsWith("GimzzyLauncher.") && !t.StartsWith("GimzzyLauncher.Program"));
        var tail = from > 0 ? types.Skip(from - 1).ToList() : types;
        var key = string.Join("\n    -> ", tail.Take(40)) + (tail.Count > 40 ? "\n    -> … (" + (tail.Count - 40) + " altri)" : "");
        chains[key] = chains.TryGetValue(key, out var n) ? n + 1 : 1;
        break;
    }
}
foreach (var kv in chains.OrderByDescending(k => k.Value).Take(max))
    Console.WriteLine($"radici: {kv.Value} istanze\n    {kv.Key}\n");
