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

var gcroot = new GCRoot(heap, found);
var chains = new Dictionary<string, int>();
foreach (var (root, path) in gcroot.EnumerateRootPaths())
{
    var types = new List<string> { root.RootKind + ":" + (heap.GetObjectType(root.Object)?.Name ?? "?") };
    for (var link = path; link != null; link = link.Next)
        types.Add(heap.GetObjectType(link.Object)?.Name ?? "?");
    // the far end of a chain is the page's own tree, the same for every page: what matters is how it is reached
    var key = string.Join("\n    -> ", types.Take(30)) + (types.Count > 30 ? "\n    -> … (" + (types.Count - 30) + " altri)" : "");
    chains[key] = chains.TryGetValue(key, out var n) ? n + 1 : 1;
}
foreach (var kv in chains.OrderByDescending(k => k.Value).Take(max))
    Console.WriteLine($"radici: {kv.Value} percorsi\n    {kv.Key}\n");
