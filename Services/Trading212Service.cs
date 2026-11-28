// -----------------------------------------------------------------------
// <copyright file="Trading212Service.cs" company="MonzoManager">
// Copyright (c) MonzoManager. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace MonzoManager.Services;

internal sealed record Trading212Connection(string Key, string Secret, string HoldingId, string AccountId, bool Demo)
{
    /// <inheritdoc />
    public override string ToString() => "Trading 212 connection (credentials redacted)";
}
internal sealed record Trading212Summary(string AccountId, decimal TotalValue, string Currency);

internal sealed class Trading212Service
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(25),
        MaxResponseContentBufferSize = 1024 * 1024,
    };
    private static readonly SemaphoreSlim RequestLock = new(1, 1);
    private static DateTimeOffset _nextRequest;
    private readonly HttpClient _client;
    private readonly string _path;

    internal Trading212Service(HttpClient? client = null, string? credentialsPath = null)
    {
        _client = client ?? Client;
        _path = credentialsPath ?? Path.Combine(LocalFiles.DataDirectory, "trading212-credentials.dat");
    }

    internal async Task<Trading212Connection?> LoadAsync()
    {
        if (!File.Exists(_path))
        {
            return null;
        }
        Trading212Connection? connection = JsonConvert.DeserializeObject<Trading212Connection>(await LocalFiles.ReadFinanceAsync(_path));
        if (connection is null || string.IsNullOrWhiteSpace(connection.Key) || string.IsNullOrWhiteSpace(connection.Secret)
            || string.IsNullOrWhiteSpace(connection.HoldingId) || string.IsNullOrWhiteSpace(connection.AccountId))
        {
            throw new InvalidDataException("The Trading 212 connection is invalid. Reconnect in Settings.");
        }
        return connection;
    }

    internal Task SaveAsync(Trading212Connection connection) =>
        LocalFiles.WriteFinanceAsync(_path, JsonConvert.SerializeObject(connection));

    internal void Disconnect() => File.Delete(_path);

    internal static ManualFinanceEntry ApplyBalance(ManualFinanceEntry entry,
        Trading212Connection connection, Trading212Summary summary)
    {
        if (entry.Id != connection.HoldingId || summary.AccountId != connection.AccountId
            || summary.Currency != "GBP" || summary.TotalValue is < 0 or > 1_000_000_000_000m)
        {
            throw new InvalidDataException("The Trading 212 summary does not match the selected balance.");
        }
        if (entry.LinkedAccountId is not null && !entry.LinkedAccountId.StartsWith("trading212:", StringComparison.Ordinal))
        {
            throw new InvalidDataException("This balance is linked to another provider. Choose an unlinked investment balance.");
        }
        return new ManualFinanceEntry
        {
            Id = entry.Id,
            Name = entry.Name,
            Type = "asset",
            Kind = "Investment",
            Amount = summary.TotalValue,
            OwnershipPercent = entry.OwnershipPercent,
            UpdatedAt = DateTimeOffset.Now,
            LinkedAccountId = "trading212:" + summary.AccountId,
        };
    }

    internal async Task<Trading212Summary> ReadAsync(Trading212Connection connection, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connection.Key) || string.IsNullOrWhiteSpace(connection.Secret)
            || connection.Key.Contains(':') || connection.Key.Length > 4096 || connection.Secret.Length > 4096)
        {
            throw new InvalidDataException("Enter a valid Trading 212 API key and secret.");
        }

        await RequestLock.WaitAsync(cancellationToken);
        try
        {
            TimeSpan delay = _nextRequest - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }

            _nextRequest = DateTimeOffset.UtcNow.AddSeconds(5);
            string environment = connection.Demo ? "demo" : "live";
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://{environment}.trading212.com/api/v0/equity/account/summary");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(connection.Key + ":" + connection.Secret)));
            using HttpResponseMessage response = await _client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                if (response.Headers.TryGetValues("x-ratelimit-reset", out var values)
                    && long.TryParse(System.Linq.Enumerable.FirstOrDefault(values), out long reset)
                    && reset > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                {
                    _nextRequest = DateTimeOffset.UtcNow.AddSeconds(Math.Min(reset - DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 60));
                }
                throw new InvalidDataException("Trading 212 is rate limiting requests. Wait a moment and refresh again.");
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new InvalidDataException("Trading 212 rejected the API key or secret.");
            }
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new InvalidDataException("Trading 212 denied access. Check the key's account-data permission and IP restrictions.");
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidDataException($"Trading 212 could not refresh the account (HTTP {(int)response.StatusCode}).");
            }

            string payload = await response.Content.ReadAsStringAsync(cancellationToken);
            try
            {
                using JsonDocument document = JsonDocument.Parse(payload);
                JsonElement root = document.RootElement;
                string currency = root.GetProperty("currency").GetString() ?? "";
                if (currency != "GBP")
                {
                    throw new InvalidDataException("This workspace requires a GBP Trading 212 account.");
                }
                string id = root.GetProperty("id").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
                decimal total = root.GetProperty("totalValue").GetDecimal();
                if (total is < 0 or > 1_000_000_000_000m
                    || connection.AccountId.Length > 0 && id != connection.AccountId)
                {
                    throw new InvalidDataException("The Trading 212 balance or account identity does not match this connection.");
                }
                return new Trading212Summary(id, total, currency);
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or KeyNotFoundException
                or InvalidOperationException or FormatException or OverflowException)
            {
                throw new InvalidDataException("Trading 212 returned an invalid account summary.");
            }
        }
        finally
        {
            RequestLock.Release();
        }
    }
}
