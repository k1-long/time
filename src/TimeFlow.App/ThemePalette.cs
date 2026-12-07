using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
namespace TimeFlow.App;
// 画刷绑定可观察颜色源，避免WPF资源自动冻结；所有控件与菜单共享同一组主题资源。
internal static class ThemePalette
{
    private static readonly string[] Keys={"BackgroundBrush","PanelBrush","SecondaryBrush","TextBrush","MutedBrush","AccentBrush","IdleBrush","DataBrush"};
    private static readonly ColorSource[] Sources=new ColorSource[Keys.Length];
    private sealed class ColorSource : INotifyPropertyChanged
    {
        public Color Value { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Set(Color color) { Value=color; PropertyChanged?.Invoke(this,new(nameof(Value))); }
    }
    internal static void Prepare()
    {
        for(int i=0;i<Keys.Length;i++)
        {
            var source=new ColorSource(); source.Set((Color)Application.Current.FindResource("Dark."+Keys[i])); Sources[i]=source;
            var brush=new SolidColorBrush(); BindingOperations.SetBinding(brush,SolidColorBrush.ColorProperty,new Binding(nameof(ColorSource.Value)){Source=source});
            Application.Current.Resources[Keys[i]]=brush;
        }
    }
    internal static void Apply(bool light) { for(int i=0;i<Keys.Length;i++) Sources[i].Set((Color)Application.Current.FindResource((light?"Light.":"Dark.")+Keys[i])); }
}
