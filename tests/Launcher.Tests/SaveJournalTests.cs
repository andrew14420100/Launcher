using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GimzzyLauncher;
using Xunit;

namespace Launcher.Tests
{
    // A crash is a step that throws and is never followed by the code after it: the folders stay as they were at that
    // instant, the journal stays, and Recover runs as at the next start.
    [Collection("SaveJournal")]
    public class SaveJournalTests : IDisposable
    {
        readonly string root = Path.Combine(Path.GetTempPath(), "gimzzy-saves-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string Profiles => Path.Combine(root, "Salvataggi", "profili");
        string Journal => Path.Combine(root, "Salvataggi", "operazione-in-corso.txt");
        string Current => Path.Combine(root, "data", "7952987A", "saves");
        string active = "Principale";

        public SaveJournalTests() { Directory.CreateDirectory(root); }
        public void Dispose() { SaveJournal.Step = null; SaveJournal.CrashAt = null; try { Directory.Delete(root, true); } catch { } }

        static void Put(string dir, string content) { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "partita.sav"), content); }
        static string Read(string dir) => File.ReadAllText(Path.Combine(dir, "partita.sav"));

        string Profile(string name, string content)
        {
            var d = Path.Combine(Profiles, name + "-1");
            Directory.CreateDirectory(d);
            SaveJournal.WriteName(d, name, "data");
            if (content != null) Put(Path.Combine(d, "7952987A"), content);
            return d;
        }
        SaveSwitchPlan Plan(string to, string target)
            => new SaveSwitchPlan { Title = "7952987A", From = active, To = to, Scope = "data", Current = Current, Target = target, Park = Path.Combine(Profiles, active + "-2") };

        // Which saves belong to which profile name, from the disk and the active name alone.
        Dictionary<string, string> Owners()
        {
            var d = new Dictionary<string, string>();
            if (File.Exists(Path.Combine(Current, "partita.sav"))) d[active] = Read(Current);
            if (Directory.Exists(Profiles))
                foreach (var p in Directory.GetDirectories(Profiles))
                {
                    var f = Path.Combine(p, "7952987A", "partita.sav");
                    if (!File.Exists(f)) continue;
                    var name = File.ReadAllText(Path.Combine(p, SaveJournal.NameFile));
                    Assert.False(d.ContainsKey(name), "two folders for profile " + name);
                    d[name] = File.ReadAllText(f);
                }
            return d;
        }

        public static IEnumerable<object[]> SwitchSteps() => new[] { "park", "move-out", "move-in", "name", "tidy" }.Select(s => new object[] { s });

        [Theory, MemberData(nameof(SwitchSteps))]
        public void A_profile_change_cut_at_any_step_keeps_every_save_with_its_profile(string step)
        {
            Put(Current, "principale");
            var target = Profile("Seconda", "seconda");
            SaveJournal.CrashAt = step;
            SaveJournal.Switch(Journal, Plan("Seconda", target), n => active = n);
            SaveJournal.CrashAt = null;

            Assert.True(File.Exists(Journal));
            var told = SaveJournal.Recover(Journal, new[] { root }, n => active = n);
            Assert.NotNull(told);
            Assert.False(File.Exists(Journal));
            var owners = Owners();
            Assert.Equal("principale", owners["Principale"]);
            Assert.Equal("seconda", owners["Seconda"]);
            Assert.Equal(2, owners.Count);
            // the change is finished once the saves of the other profile are in place, undone before that
            Assert.Equal(step == "name" || step == "tidy" ? "Seconda" : "Principale", active);
            Assert.Null(SaveJournal.Recover(Journal, new[] { root }, n => active = n));
        }

        [Fact]
        public void Changing_to_an_empty_profile_and_back_loses_nothing()
        {
            Put(Current, "principale");
            var empty = Path.Combine(Profiles, "Nuova-1"); Directory.CreateDirectory(Path.Combine(empty, "7952987A")); SaveJournal.WriteName(empty, "Nuova", "data");
            SaveJournal.Switch(Journal, Plan("Nuova", empty), n => active = n);
            Assert.Equal("Nuova", active);
            Assert.Empty(Directory.GetFiles(Current));
            Put(Current, "nuova");
            var back = Directory.GetDirectories(Profiles).Single(d => File.ReadAllText(Path.Combine(d, SaveJournal.NameFile)) == "Principale");
            SaveJournal.Switch(Journal, Plan("Principale", back), n => active = n);
            var owners = Owners();
            Assert.Equal("principale", owners["Principale"]);
            Assert.Equal("nuova", owners["Nuova"]);
            Assert.False(File.Exists(Journal));
        }

        [Fact]
        public void A_failure_during_the_change_puts_everything_back_at_once()
        {
            Put(Current, "principale");
            var target = Profile("Seconda", "seconda");
            // the incoming folder cannot move: something holds a file in it
            SaveJournal.Step = s => { if (s == "move-in") throw new IOException("in uso"); };
            Assert.Throws<IOException>(() => SaveJournal.Switch(Journal, Plan("Seconda", target), n => active = n));
            Assert.Equal("Principale", active);
            Assert.Equal("principale", Read(Current));
            Assert.False(File.Exists(Journal));
            Assert.Single(Directory.GetDirectories(Profiles));
        }

        public static IEnumerable<object[]> SwapSteps() => new[] { "move-out", "move-in", "tidy" }.Select(s => new object[] { s });

        [Theory, MemberData(nameof(SwapSteps))]
        public void An_import_cut_at_any_step_leaves_one_whole_set_in_place(string step)
        {
            Put(Current, "vecchi");
            var stage = Path.Combine(root, "Salvataggi", "tmp", "1"); Put(stage, "importati");
            SaveJournal.CrashAt = step;
            SaveJournal.Swap(Journal, Current, stage);
            SaveJournal.CrashAt = null;

            Assert.NotNull(SaveJournal.Recover(Journal, new[] { root }, n => active = n));
            Assert.Equal(step == "tidy" ? "importati" : "vecchi", Read(Current));
            Assert.Equal(new[] { Current }, Directory.GetDirectories(Path.GetDirectoryName(Current)));
            Assert.False(Directory.Exists(stage));
            Assert.False(File.Exists(Journal));
        }

        [Fact]
        public void A_journal_naming_folders_elsewhere_or_cut_short_touches_nothing()
        {
            Put(Current, "principale");
            var outside = Path.Combine(Path.GetTempPath(), "fuori-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(Path.GetDirectoryName(Journal));
            File.WriteAllText(Journal, "op\tswap\ncurrent\t" + Current + "\nstage\t" + outside + "\naside\t" + Current + ".prima-1\nhad_current\t1\nend\n");
            Assert.Contains("non è leggibile", SaveJournal.Recover(Journal, new[] { root }, n => active = n));
            Assert.Equal("principale", Read(Current));
            File.WriteAllText(Journal, "op\tswitch\ntitle\t7952987A\nfrom\tPrincipale\n");   // no end: written halfway
            Assert.Contains("non è leggibile", SaveJournal.Recover(Journal, new[] { root }, n => active = n));
            Assert.Equal("principale", Read(Current));
            Assert.Equal("Principale", active);
        }
    }
}
