using System.Windows;

namespace KCViewer.Fork.KcvViews;

/// <summary>Fork: 진척 상황 수정 (see the XAML), opened from the quest panel's progress menu for a quest with a tracker.</summary>
public partial class KcvQuestProgressWindow
{
	private KcvQuestProgressViewModel ViewModel { get; }

	public KcvQuestProgressWindow(KcvQuestProgressViewModel viewModel)
	{
		InitializeComponent();

		ViewModel = viewModel;
		DataContext = viewModel;
	}

	private void OnResetClick(object sender, RoutedEventArgs e) => ViewModel.ResetAll();

	private void OnOkClick(object sender, RoutedEventArgs e)
	{
		ViewModel.Apply();
		DialogResult = true;
	}
}
