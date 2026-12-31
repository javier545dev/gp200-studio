// Our own (odd/tasks/studio-effect-artwork.md S2): Ajustes -> App -> Imágenes. "Carpeta de imágenes propia" (Elegir… / Quitar and the current
// path): pictures there with the same relative names as the shipped ones win over them. The folder is only referenced by path in the app
// preferences (effect-artwork.json under AppPaths.Root); nothing is copied. Nothing here reads or writes the pedal.
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace Gp200.Replica;

internal sealed partial class SettingsAreaWindow
{
    readonly EffectArtwork artwork;
    readonly Func<Window?, string?, Task<string?>> pickArtworkFolder;
    TextBlock? artworkPath;
    TextBlock? artworkStatus;
    Button? artworkClear;

    /// <summary>Row (and page) of the images folder: the last of «App».</summary>
    internal int ImagesRow => audio is null ? AudioRow : AudioRow + 1;

    void ArtworkPage(StackPanel panel, Func<StackPanel, string, StackPanel> card)
    {
        var choose = new Button { Name = "ArtworkFolderChoose", Content = MacText.T("Elegir…") };
        artworkClear = new Button { Name = "ArtworkFolderClear", Content = MacText.T("Quitar") };
        choose.Click += (_, _) => pending = ChooseArtworkFolderAsync();
        artworkClear.Click += (_, _) => ClearArtworkFolder();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { choose, artworkClear } };
        artworkPath = new TextBlock
        {
            Name = "ArtworkFolderPath", FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(0, 6, 0, 2),
        };
        artworkStatus = new TextBlock
        {
            Name = "ArtworkFolderStatus", FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(0, 0, 0, 6),
        };

        var rows = card(panel, MacText.T("Carpeta de imágenes propia"));
        rows.Children.Add(AreaControls.Row(MacText.T("Carpeta de imágenes propia"), buttons));
        rows.Children.Add(artworkPath);
        rows.Children.Add(artworkStatus);
        panel.Children.Add(AreaKit.Hint(MacText.T("Las imágenes de esa carpeta se usan antes que las de la app, como fondo de cada bloque, del inspector y del selector de efectos. Usa los mismos nombres: effects_bg/<TIPO>/<Modelo>.png, y effects_bg/NAM/NAM_<Modelo>.png para NAM.")));
        panel.Children.Add(AreaKit.Hint(MacText.T("La carpeta solo se guarda como ruta en las preferencias: no se copia nada. Si no existe o una imagen no se puede leer, se usa la imagen de la app o el color del bloque.")));
        RefreshArtwork();
    }

    async Task ChooseArtworkFolderAsync()
    {
        string? folder = await pickArtworkFolder(TopLevel.GetTopLevel(this) as Window, artwork.OwnFolder);
        if (folder is null) return;
        bool saved = artwork.SetOwnFolder(folder);
        RefreshArtwork(saved ? MacText.T("Carpeta elegida: sus imágenes se usan antes que las de la app.") : MacText.T("Carpeta elegida, pero no se pudo guardar en las preferencias: vale hasta cerrar la app."), error: !saved);
    }

    void ClearArtworkFolder()
    {
        if (artwork.OwnFolder is null) return;
        bool saved = artwork.SetOwnFolder(null);
        RefreshArtwork(saved ? MacText.T("Carpeta quitada: se usan las imágenes de la app.") : MacText.T("Carpeta quitada, pero no se pudo guardar en las preferencias."), error: !saved);
    }

    /// <summary>Makes the page show the folder now in use (path, whether it exists, whether Quitar applies) and an optional message.</summary>
    void RefreshArtwork(string? message = null, bool error = false)
    {
        if (artworkPath is null || artworkStatus is null || artworkClear is null) return;
        var folder = artwork.OwnFolder;
        artworkPath.Text = folder is null ? MacText.T("Sin carpeta propia: se usan las imágenes de la app.") : folder;
        artworkClear.IsEnabled = folder is not null;
        artworkStatus.Text = message ?? (folder is not null && !artwork.OwnFolderExists ? MacText.T("La carpeta no se encuentra: se usan las imágenes de la app.") : "");
        artworkStatus.Foreground = error || (message is null && folder is not null && !artwork.OwnFolderExists) ? UiTheme.Danger : UiTheme.Text2;
        artworkStatus.IsVisible = artworkStatus.Text.Length > 0;
    }

    /// <summary>The real folder picker, over the window that holds the area.</summary>
    static async Task<string?> PickArtworkFolder(Window? owner, string? start)
    {
        if (owner is null) return null;
        var options = new FolderPickerOpenOptions { Title = MacText.T("Carpeta de imágenes propia"), AllowMultiple = false };
        if (start is not null && Directory.Exists(start)) options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(start);
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(options);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }
}
