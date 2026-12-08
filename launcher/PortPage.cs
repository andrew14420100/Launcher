using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        readonly PortManager ports = new PortManager(Path.Combine(P.UserData, "PortProviders"));

        void PortAction<T>(Func<T> work, Action<T> completed)
        {
            if (pkgBusy || luBusy) { Toast("Un'operazione è già in corso.", "info"); return; }
            pkgBusy = true;
            Bg(work, result => { pkgBusy = false; completed(result); },
                error => { pkgBusy = false; Error("Operazione motore non completata", error.Message); });
        }

        void ImportLocalPort()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Archivio ZIP (*.zip)|*.zip", Title = "Importa un port da ZIP" };
            if (dialog.ShowDialog(W) != true) return;
            var file = dialog.FileName;
            PortAction(() => ports.InspectLocal(file), package =>
            {
                var body = new StackPanel();
                var name = new TextBox { Text = package.Name, MaxLength = 100 };
                var version = new TextBox { Text = package.Version, MaxLength = 90 };
                var entry = new ComboBox { MaxWidth = 610 };
                foreach (var executable in package.Executables.Keys) entry.Items.Add(executable);
                entry.SelectedIndex = entry.Items.Count == 1 ? 0 : -1;
                body.Children.Add(Check(false, "Origine del pacchetto da verificare",
                    "Nome e versione suggeriti dal nome dello ZIP. Conferma solo un pacchetto legittimo di cui conosci la provenienza.", true));
                body.Children.Add(Row("Nome del port", "Usa lo stesso nome per importarne una nuova versione.", name));
                body.Children.Add(Row("Versione", "Lascia vuoto se la versione non è indicata.", version));
                body.Children.Add(Row("Eseguibile Windows", "Scegli il programma da avviare.", entry));
                ShowDialog("Importa ZIP locale", Path.GetFileName(file), body, 730,
                    ("Installa", "PrimaryButton", () =>
                    {
                        string portName = name.Text, portVersion = version.Text, executable = entry.SelectedItem as string;
                        PortAction(() => ports.InstallLocal(file, package, portName, portVersion, executable), id =>
                        {
                            Cfg["quick_port"] = id;
                            Show(current == "updates" ? "updates" : "home");
                            Toast("Port installato.");
                        });
                    }),
                    ("Annulla", "GhostButton", null));
            });
        }

    }
}
