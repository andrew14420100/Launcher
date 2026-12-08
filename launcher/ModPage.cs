using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        void ImportModZip()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Archivio ZIP (*.zip)|*.zip", Title = "Importa una mod" };
            if (dialog.ShowDialog(W) != true) return;
            var path = dialog.FileName;
            PortAction(() => ports.InspectMod(path), preview => ShowModPreview(path, preview, true));
        }

        void ShowModPreview(string path, ModPreview preview, bool importing)
        {
            var body = new StackPanel();
            if (!preview.GimzzyShaders) body.Children.Add(Check(preview.BlockReason == null, preview.BlockReason == null ? "Struttura mod riconosciuta" : "Installazione automatica non disponibile",
                preview.BlockReason ?? (preview.Files.Length + " file di dati da copiare in mods/ accanto all’eseguibile della copia di avvio.")));
            if (preview.HasNativeProgram && !preview.GimzzyShaders)
                body.Children.Add(T("Lo ZIP contiene un programma o un componente nativo. Il launcher lo conserva per consultare i documenti.", "Muted"));
            if (preview.GimzzyShaders) body.Children.Add(Check(true, "Shader sostitutivi per GIMZZY incluso", "Si applicano in una cartella separata al lancio."));
            var documents = preview.Instructions.Keys.ToArray();
            if (documents.Length > 0)
            {
                var files = new ComboBox { ItemsSource = documents, MaxWidth = 620, SelectedIndex = 0 };
                var text = new TextBox {
                    IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Height = 230,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = preview.Instructions[documents[0]]
                };
                files.SelectionChanged += (_, __) =>
                {
                    if (files.SelectedItem is string name) text.Text = preview.Instructions[name];
                };
                body.Children.Add(T("Istruzioni incluse nello ZIP", "Body"));
                body.Children.Add(files);
                body.Children.Add(text);
            }
            else body.Children.Add(T("Nessuna istruzione testuale riconosciuta.", "Muted"));
            var view = new ScrollViewer { Content = body, MaxHeight = Math.Max(240, W.ActualHeight - 260) };
            var close = ("Chiudi", "GhostButton", (Action)null);
            if (!importing) ShowDialog("Istruzioni della mod", preview.Name, view, 760, close);
            else ShowDialog("Importa mod ZIP", preview.Name, view, 760,
                ("Salva nella libreria", "PrimaryButton", () => PortAction(() => ports.ImportMod(path, preview), imported =>
                {
                    bool supported = Cfg["quick_port"].Length == 0 ? preview.GimzzyShaders : preview.BlockReason == null;
                    if (supported) QuickMod = Path.GetFileName(imported);
                    Show(current == "updates" ? "updates" : "home");
                    Toast(supported ? "Mod salvata e selezionata." : "Pacchetto salvato nella libreria. Attivazione non disponibile per il port selezionato.");
                })), close);
        }
    }
}
