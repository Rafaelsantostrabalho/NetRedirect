
using NetRedirect.Engine;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace NetRedirect.UI;

public partial class MainWindow : Window
{
    private bool _isLoadingSettings;
    private bool _settingsSaved;

    private NetRedirectSettings _settings = new();

    public MainWindow()
    {
        InitializeComponent();

        // Usa o armazenamento compartilhado do Engine.
        _settings = SettingsStore.Load();

        LoadAdapters();
        UpdateStatus();
    }

    
    private void LoadAdapters()
        {
    // Declarada fora do try para continuar acessível abaixo.
            var adapters = NetworkAdapterInfo.GetAdapters()
            .Where(adapter => adapter.IsSelectable)
            .ToList();

                 _isLoadingSettings = true;

        try
        {
        AdapterComboBox.ItemsSource = adapters;
        BackupAdapterComboBox.ItemsSource = adapters;

        // Restaura somente os adaptadores configurados.
        // Não escolhe interfaces automaticamente.
        AdapterComboBox.SelectedItem = adapters
            .FirstOrDefault(
                adapter => adapter.Id == _settings.PrimaryAdapterId);

        BackupAdapterComboBox.SelectedItem = adapters
            .FirstOrDefault(
                adapter => adapter.Id == _settings.BackupAdapterId);
    }
    finally
    {
        _isLoadingSettings = false;
    }

    if (adapters.Count == 0)
    {
        AdapterDetailsText.Text =
            "Nenhuma conexão disponível.";

        StatusText.Text =
            "Conecte uma interface de rede para continuar.";
    }
}


    private void SaveSettings()
    {
        try
        {
            var primary =
                AdapterComboBox.SelectedItem as NetworkAdapterInfo;

            var backup =
                BackupAdapterComboBox.SelectedItem as NetworkAdapterInfo;

            _settings.PrimaryAdapterId = primary?.Id;
            _settings.BackupAdapterId = backup?.Id;

            // Não permite salvar a mesma interface nos dois papéis.
            if (primary is not null &&
                backup is not null &&
                primary.Id == backup.Id)
            {
                _settingsSaved = false;

                StatusText.Text =
                    "CONFIGURAÇÃO INVÁLIDA\n" +
                    "Principal e backup devem ser interfaces diferentes.";

                return;
            }

            SettingsStore.Save(_settings);
            _settingsSaved = true;
        }
        catch (Exception ex)
        {
            _settingsSaved = false;

            MessageBox.Show(
                $"Não foi possível salvar a configuração.\n\n" +
                ex.Message,
                "NetRedirect - Erro ao salvar",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void RefreshButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        LoadAdapters();
        UpdateStatus();

        StatusText.Text =
            "Lista de conexões atualizada.";
    }

    // Mantido para compatibilidade com o XAML.
    // Nenhum executável é selecionado ou monitorado.
    private void SelectExeButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        MessageBox.Show(
            "A seleção de executáveis foi desativada.",
            "NetRedirect",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void AdapterComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (AdapterComboBox.SelectedItem
            is NetworkAdapterInfo adapter)
        {
            AdapterDetailsText.Text =
                $"Nome: {adapter.Name}\n" +
                $"Categoria: {adapter.Category}\n" +
                $"IPv4: {adapter.IPv4Address}\n" +
                $"Gateway: {adapter.Gateway}\n" +
                $"GUID: {adapter.Id}";
        }
        else
        {
            AdapterDetailsText.Text =
                "Nenhuma conexão principal selecionada.";
        }

        if (!_isLoadingSettings)
            SaveSettings();

        UpdateStatus();
    }

    private void BackupAdapterComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (!_isLoadingSettings)
            SaveSettings();

        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var primary =
            AdapterComboBox.SelectedItem as NetworkAdapterInfo;

        var backup =
            BackupAdapterComboBox.SelectedItem as NetworkAdapterInfo;

        SelectedApplicationText.Text =
            "Modo sem seleção de executável";

        SelectedAdapterText.Text = primary is null
            ? "Nenhuma conexão principal selecionada"
            : $"{primary.Name} — {primary.Category}";

        if (primary is null || backup is null)
        {
            StatusText.Text =
                "CONFIGURAÇÃO INCOMPLETA\n" +
                "Selecione uma conexão principal e uma de backup. " +
                "O failover ainda não está ativo.";

            return;
        }

        if (primary.Id == backup.Id)
        {
            StatusText.Text =
                "CONFIGURAÇÃO INVÁLIDA\n" +
                "Escolha duas interfaces diferentes.";

            return;
        }

        StatusText.Text = _settingsSaved
            ? "CONFIGURAÇÃO SALVA\n" +
              "Principal e backup definidos. " +
              "O monitoramento ainda não executa alterações de rota."
            : "CONFIGURAÇÃO PENDENTE\n" +
              "Verifique se as interfaces foram salvas.";
    }
}
    