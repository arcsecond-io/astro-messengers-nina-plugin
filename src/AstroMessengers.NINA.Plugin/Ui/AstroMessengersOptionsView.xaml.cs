using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace AstroMessengers.NINA.Plugin.Ui;

public partial class AstroMessengersOptionsView : UserControl {
    public AstroMessengersOptionsView() {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>PasswordBox.Password is not bindable: push it into the VM, which clears it after each sign-in attempt.</summary>
    private void PasswordBoxControl_PasswordChanged(object sender, RoutedEventArgs e) {
        if (DataContext is AstroMessengersOptionsViewModel vm && sender is PasswordBox box) vm.PasswordEntry = box.Password;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) {
        if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= OnViewModelPropertyChanged;
        if (e.NewValue is INotifyPropertyChanged now) now.PropertyChanged += OnViewModelPropertyChanged;
    }

    /// <summary>When the VM drops the password, empty the box too.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName != nameof(AstroMessengersOptionsViewModel.PasswordEntry)) return;
        if (sender is not AstroMessengersOptionsViewModel vm || vm.PasswordEntry.Length > 0) return;
        Dispatcher.BeginInvoke(() => {
            if (PasswordBoxControl.Password.Length > 0) PasswordBoxControl.Clear();
        });
    }
}
