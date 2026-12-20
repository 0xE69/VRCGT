using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using VRCGroupTools.Data;

namespace VRCGroupTools.Views;

// Remember manual column resizes, leaving proportional and automatic columns responsive.
public static class WorkspaceTables
{
    private static readonly DependencyProperty Tracked = DependencyProperty.RegisterAttached(
        "Tracked", typeof(bool), typeof(WorkspaceTables), new PropertyMetadata(false));

    public static void Register(IDatabaseService database)
    {
        EventManager.RegisterClassHandler(typeof(DataGrid), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => Attach((DataGrid)sender, database)));
    }

    private static T? Ancestor<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is Visual && child is not T) child = VisualTreeHelper.GetParent(child);
        return child as T;
    }

    private static async void Attach(DataGrid grid, IDatabaseService db)
    {
        if ((bool)grid.GetValue(Tracked) || grid.Columns.Count < 2 || !grid.CanUserResizeColumns) return;
        grid.SetValue(Tracked, true);
        var view = Ancestor<UserControl>(grid)?.GetType().Name ?? Window.GetWindow(grid)?.GetType().Name;
        if (view == null) return;
        var signature = string.Join("|", grid.Columns.Select(c => c.Header?.ToString()));
        var key = "grid-v1-" + view + "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(grid.Name + "|" + signature)))[..24];
        var changed = false;
        var writes = new SemaphoreSlim(1);
        grid.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(async (_, e) =>
        {
            if (Ancestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject) == null || e.Canceled) return;
            changed = true;
            var widths = grid.Columns.Select(c => c.CanUserResize && c.Width.IsAbsolute ? c.Width.Value : 0).ToArray();
            await writes.WaitAsync();
            try { await Task.Run(() => db.SaveSettingAsync(key, widths)); }
            catch (Exception ex) { Console.WriteLine($"[LAYOUT] Save failed {ex.GetType().Name}"); }
            finally { writes.Release(); }
        }), true);
        try
        {
            var widths = await Task.Run(() => db.GetSettingAsync<double[]>(key));
            if (!changed && widths != null) Apply(grid, widths);
        }
        catch (Exception ex) { Console.WriteLine($"[LAYOUT] Load failed {ex.GetType().Name}"); }
    }

    public static void Apply(DataGrid grid, double[] widths)
    {
        if (widths.Length != grid.Columns.Count) return;
        for (var i = 0; i < widths.Length; i++)
        {
            var column = grid.Columns[i];
            if (column.CanUserResize && widths[i] is >= 40 and <= 1500)
                column.Width = new DataGridLength(Math.Clamp(widths[i], column.MinWidth, column.MaxWidth));
        }
    }
}
