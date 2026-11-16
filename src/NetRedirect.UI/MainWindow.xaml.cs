
using Microsoft.Win32;
using NetRedirect.Engine;
using System.Windows;
using System.Windows.Controls;

namespace NetRedirect.UI;

public partial class MainWindow : Window
{
    private string? _selectedExecutable;

    public MainWindow()
    {
        InitializeComponent();
        LoadAdapters();
    }

    private void LoadAdapters()
    {
        var adapters = NetworkAdapterInfo.GetAdapters()
            .Where(adapter => adapter.IsSelectable)
            .ToList();

        AdapterComboBox.ItemsSource = adapters;

        var samsungAdapter = adapters.FirstOrDefault(
            adapter => adapter.Category == "Samsung USB");

        AdapterComboBox.SelectedItem =
            samsungAdapter ?? adapters.FirstOrDefault();

        if (adapters.Count == 0)
        {
            AdapterDetailsText.Text =
                "Nenhuma conexão disponível.";

            StatusText.Text =
                "Conecte uma interface de rede para continuar.";
        }
    }

    private void RefreshButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        LoadAdapters();

        StatusText.Text =
            "Lista de conexões atualizada.";
    }

    private void SelectExeButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Selecione o aplicativo",
            Filter = "Aplicativos (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
            return;

        _selectedExecutable = dialog.FileName;

        ExecutablePathTextBox.Text =
            _selectedExecutable;

        UpdateStatus();
    }

    private void AdapterComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (AdapterComboBox.SelectedItem
            is not NetworkAdapterInfo adapter)
        {
            AdapterDetailsText.Text =
                "Nenhuma conexão selecionada.";

            return;
        }

        AdapterDetailsText.Text =
            $"Nome: {adapter.Name}\n" +
            $"Categoria: {adapter.Category}\n" +
            $"IPv4: {adapter.IPv4Address}\n" +
            $"Gateway: {adapter.Gateway}\n" +
            $"GUID: {adapter.Id}";

        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var adapter =
            AdapterComboBox.SelectedItem as NetworkAdapterInfo;

        if (string.IsNullOrWhiteSpace(_selectedExecutable))
        {
            StatusText.Text =
                "Selecione o executável que deseja configurar.";

            return;
        }

        if (adapter is null)
        {
            StatusText.Text =
                "Selecione uma conexão de rede.";

            return;
        }

        StatusText.Text =
            $"Executável: {System.IO.Path.GetFileName(_selectedExecutable)}\n" +
            $"Conexão escolhida: {adapter.Name}\n\n" +
            "Seleção registrada na interface. " +
            "O redirecionamento ainda não está ativo.";
    }
}
