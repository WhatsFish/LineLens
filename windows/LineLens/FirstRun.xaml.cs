using System.Windows;
using System.Windows.Controls;

namespace LineLens;

public partial class FirstRun : UserControl
{
    private readonly bool returning;
    internal event Action? Exit, Connect, Local;
    internal StudyView Card => Lesson.Card;
    internal LookupText Source => Lesson.Source;
    internal Button ReturnPhrase => Lesson.ReturnPhrase;
    internal DockPanel Waiting => Lesson.Waiting;
    internal ScrollViewer Scroll => Lesson.Scroll;

    internal FirstRun(bool returning, bool hasModel)
    {
        InitializeComponent();
        this.returning = returning;
        ReturnHome.Visibility = returning ? Visibility.Visible : Visibility.Collapsed;
        LocalFollow.Visibility = hasModel ? Visibility.Collapsed : Visibility.Visible;
        Lesson.Exit += Back;
        Lesson.Connect += () => Connect?.Invoke();
        if (hasModel)
        {
            Lesson.Continue.Content = "返回主页";
            Lesson.ReturnHome += () => Exit?.Invoke();
        }
        Loaded += (_, _) => TrySample.Focus();
    }

    private void ChooseModel(object sender, RoutedEventArgs e) => Connect?.Invoke();
    private void ChooseLocal(object sender, RoutedEventArgs e) => Local?.Invoke();
    private void GoBack(object sender, RoutedEventArgs e) => Back();
    private async void Play(object sender, RoutedEventArgs e) => await PlayAsync(!SystemParameters.ClientAreaAnimation);

    internal Task PlayAsync(bool reducedMotion)
    {
        Welcome.Visibility = ReturnHome.Visibility = Visibility.Collapsed;
        Lesson.Visibility = Visibility.Visible;
        return Lesson.PlayAsync(reducedMotion);
    }

    internal void Stop() => Lesson.Stop();

    internal void Back()
    {
        if (Lesson.Visibility != Visibility.Visible) { Exit?.Invoke(); return; }
        Stop();
        Lesson.Visibility = Visibility.Collapsed;
        Welcome.Visibility = Visibility.Visible;
        ReturnHome.Visibility = returning ? Visibility.Visible : Visibility.Collapsed;
        TrySample.Focus();
    }
}
