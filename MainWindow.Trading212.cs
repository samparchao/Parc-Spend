// -----------------------------------------------------------------------
// <copyright file="MainWindow.Trading212.cs" company="MonzoManager">
// Copyright (c) MonzoManager. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonzoManager.Services;

namespace MonzoManager;

public sealed partial class MainWindow
{
    private readonly Trading212Service _trading212Service = new();

    private async Task ShowTrading212ConnectionAsync()
    {
        Trading212Connection? connection;
        try
        {
            connection = await _trading212Service.LoadAsync();
        }
        catch (Exception exception) when (exception is IOException or Newtonsoft.Json.JsonException
            or System.Security.Cryptography.CryptographicException or FormatException)
        {
            Trading212Status.Text = "The saved Trading 212 connection could not be read. Disconnect it and reconnect.";
            Trading212Disconnect.IsEnabled = true;
            Trading212Refresh.IsEnabled = false;
            Trading212ConnectionLabel.Text = "Trading 212 needs attention";
            Trading212ConnectionDot.Fill = Brush("#E7AE78");
            return;
        }
        ManualFinanceEntry? entry = _holdings.FirstOrDefault(item => item.Id == connection?.HoldingId);
        bool linked = connection is not null && entry?.LinkedAccountId == "trading212:" + connection.AccountId;
        Trading212ConnectionLabel.Text = linked
            ? connection!.Demo ? "Trading 212 demo connected" : "Trading 212 connected"
            : connection is null ? "Trading 212 not connected" : "Trading 212 needs attention";
        Trading212ConnectionDot.Fill = Brush(linked ? "#6CE4BD" : connection is null ? "#899490" : "#E7AE78");
        Trading212Refresh.IsEnabled = Trading212Disconnect.IsEnabled = connection is not null;
        Trading212Status.Text = connection is null ? "Connect your Stocks & Shares ISA to a tracked investment balance."
            : entry is null ? "The linked balance is missing. Choose an existing balance with Connect."
            : $"{entry.Name} · {(connection.Demo ? "Demo account" : "Live account")} · "
                + (entry.UpdatedAt is { } updated ? $"last updated {updated:dd MMM yyyy, HH:mm}" : "awaiting first refresh");
    }

    private async void ConnectTrading212_Click(object sender, RoutedEventArgs e)
    {
        await RunFinanceActionAsync(async () =>
        {
            ManualFinanceEntry[] choices = _holdings.Where(entry => !IsDebt(entry)
                && (entry.LinkedAccountId is null || entry.LinkedAccountId.StartsWith("trading212:", StringComparison.Ordinal))).ToArray();
            if (choices.Length == 0)
            {
                SetStatus("Add your ISA as a tracked investment balance in Net worth, then connect Trading 212.", InfoBarSeverity.Informational);
                return;
            }

            Trading212Connection? previous = await _trading212Service.LoadAsync();
            var key = new PasswordBox { Header = "API key" };
            var secret = new PasswordBox { Header = "API secret" };
            var target = new ComboBox
            {
                Header = "Balance to update",
                ItemsSource = choices,
                DisplayMemberPath = nameof(ManualFinanceEntry.Name),
                SelectedIndex = Array.FindIndex(choices, item => item.Id == previous?.HoldingId),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                PlaceholderText = "Choose your Stocks & Shares ISA",
            };
            var demo = new CheckBox { Content = "Use Trading 212 demo account", IsChecked = previous?.Demo ?? false };
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock
            {
                Text = "Create an API key in your Trading 212 Stocks & Shares ISA with read-only account-data permission. Select the existing ISA balance that this connection should update.",
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(target);
            panel.Children.Add(key);
            panel.Children.Add(secret);
            panel.Children.Add(demo);
            panel.Children.Add(error);
            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = "Connect Trading 212",
                Content = panel,
                PrimaryButtonText = "Connect and refresh",
                CloseButtonText = "Cancel",
            };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                error.Text = target.SelectedItem is not ManualFinanceEntry ? "Choose the balance for this ISA."
                    : string.IsNullOrWhiteSpace(key.Password) || string.IsNullOrWhiteSpace(secret.Password)
                    ? "Enter both the API key and secret." : "";
                args.Cancel = error.Text.Length > 0;
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || target.SelectedItem is not ManualFinanceEntry selected)
            {
                return;
            }

            var connection = new Trading212Connection(key.Password.Trim(), secret.Password.Trim(), selected.Id, "", demo.IsChecked == true);
            key.Password = secret.Password = "";
            Trading212Summary summary;
            try
            {
                summary = await _trading212Service.ReadAsync(connection);
            }
            catch (InvalidDataException exception)
            {
                SetStatus(exception.Message, InfoBarSeverity.Warning);
                return;
            }
            connection = connection with { AccountId = summary.AccountId };
            await _trading212Service.SaveAsync(connection);
            await SaveTrading212BalanceAsync(connection, summary);
            if (previous is not null && previous.HoldingId != selected.Id)
            {
                await ClearTrading212LinkAsync(previous);
            }
            await LoadManualFinanceAsync();
            await ShowTrading212ConnectionAsync();
            SetStatus($"Trading 212 refreshed {selected.Name}.", InfoBarSeverity.Success);
        }, "Could not connect Trading 212. Check your key, account-data permission and connection settings.");
    }

    private async void RefreshTrading212_Click(object sender, RoutedEventArgs e)
    {
        await RunFinanceActionAsync(async () =>
        {
            Trading212Connection connection = await _trading212Service.LoadAsync()
                ?? throw new InvalidDataException("Connect Trading 212 first.");
            Trading212Summary summary;
            try
            {
                summary = await _trading212Service.ReadAsync(connection);
            }
            catch (InvalidDataException exception)
            {
                SetStatus(exception.Message, InfoBarSeverity.Warning);
                return;
            }
            await SaveTrading212BalanceAsync(connection, summary);
            await LoadManualFinanceAsync();
            await ShowTrading212ConnectionAsync();
            SetStatus("Trading 212 balance refreshed.", InfoBarSeverity.Success);
        }, "Trading 212 could not refresh. The previously saved balance is still available.");
    }

    private Task SaveTrading212BalanceAsync(Trading212Connection connection, Trading212Summary summary) =>
        _manualFinanceService.UpdateEntryAsync(connection.HoldingId,
            entry => Trading212Service.ApplyBalance(entry, connection, summary));

    private Task ClearTrading212LinkAsync(Trading212Connection connection) =>
        _holdings.Any(entry => entry.Id == connection.HoldingId)
            ? _manualFinanceService.UpdateEntryAsync(connection.HoldingId, entry => new ManualFinanceEntry
            {
                Id = entry.Id,
                Name = entry.Name,
                Type = entry.Type,
                Kind = entry.Kind,
                Amount = entry.Amount,
                OwnershipPercent = entry.OwnershipPercent,
                UpdatedAt = entry.UpdatedAt,
                LinkedAccountId = entry.LinkedAccountId == "trading212:" + connection.AccountId ? null : entry.LinkedAccountId,
            })
            : Task.CompletedTask;

    private async void DisconnectTrading212_Click(object sender, RoutedEventArgs e)
    {
        await RunFinanceActionAsync(async () =>
        {
            if (!await ConfirmAsync("Disconnect Trading 212?", "Remove its saved credentials and keep the last balance for manual updates?", "Disconnect"))
            {
                return;
            }
            Trading212Connection? connection = null;
            try
            {
                connection = await _trading212Service.LoadAsync();
            }
            catch (Exception exception) when (exception is IOException or Newtonsoft.Json.JsonException
                or System.Security.Cryptography.CryptographicException or FormatException)
            {
                // Credentials can be removed even when their saved contents are unreadable.
            }
            if (connection is not null)
            {
                await ClearTrading212LinkAsync(connection);
            }
            _trading212Service.Disconnect();
            await LoadManualFinanceAsync();
            await ShowTrading212ConnectionAsync();
            SetStatus("Trading 212 disconnected.", InfoBarSeverity.Success);
        }, "Could not disconnect Trading 212.");
    }
}
