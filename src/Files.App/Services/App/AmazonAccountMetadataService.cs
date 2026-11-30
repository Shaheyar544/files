// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Net.Http;
using System.Text;
using Windows.Storage;
using IO = System.IO;

namespace Files.App.Services
{
	internal sealed class AmazonAccountMetadataService : IAmazonAccountMetadataService
	{
		private const string StorageFileName = "amazon_account_metadata.json";
		private static readonly TimeSpan SyncDebounceDelay = TimeSpan.FromMilliseconds(1500);

		private readonly object _gate = new();
		private readonly Dictionary<string, AmazonAccountMetadata> _byPath = new(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<ulong, AmazonAccountMetadata> _byFrn = [];
		private readonly Dictionary<string, AmazonAccountMetadata> _pendingSyncByPath = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _knownFolderPaths = new(StringComparer.OrdinalIgnoreCase);
		private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(25) };
		private readonly ILayoutSettingsService _layoutSettings;
		private readonly string _storagePath;

		private CancellationTokenSource? _debounceCts;
		private bool _isLoaded;

		public event EventHandler? MetadataSynced;

		public string LastSyncStatus { get; private set; } = string.Empty;

		public AmazonAccountMetadataService(ILayoutSettingsService layoutSettings)
		{
			_layoutSettings = layoutSettings;
			_storagePath = IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, StorageFileName);
		}

		public AmazonAccountMetadata? GetMetadata(string? path, ulong? frn = null)
		{
			var normalizedPath = NormalizePath(path);
			if (string.IsNullOrEmpty(normalizedPath) && frn is null)
				return null;

			lock (_gate)
			{
				EnsureLoadedLocked();

				if (!string.IsNullOrEmpty(normalizedPath))
					_knownFolderPaths.Add(normalizedPath);

				if (!string.IsNullOrEmpty(normalizedPath) && _byPath.TryGetValue(normalizedPath, out var byPathEntry))
				{
					if (frn is not null && byPathEntry.Frn != frn)
					{
						if (byPathEntry.Frn is { } oldFrn)
							_byFrn.Remove(oldFrn);

						byPathEntry.Frn = frn;
						_byFrn[frn.Value] = byPathEntry;
						SaveLocked();
					}

					return Clone(byPathEntry);
				}

				if (frn is not null && _byFrn.TryGetValue(frn.Value, out var byFrnEntry))
				{
					if (!string.IsNullOrEmpty(normalizedPath) && !string.Equals(byFrnEntry.Path, normalizedPath, StringComparison.OrdinalIgnoreCase))
					{
						if (!string.IsNullOrEmpty(byFrnEntry.Path))
							_byPath.Remove(byFrnEntry.Path);

						byFrnEntry.Path = normalizedPath;
						_byPath[normalizedPath] = byFrnEntry;
						SaveLocked();
					}

					return Clone(byFrnEntry);
				}

				return null;
			}
		}

		public void SetMetadata(string path, ulong? frn, AmazonAccountMetadata values)
		{
			var normalizedPath = NormalizePath(path);
			if (string.IsNullOrEmpty(normalizedPath))
				return;

			var normalizedStatus = NormalizeOptionalText(values.AccountStatus);
			var normalizedCountry = NormalizeOptionalText(values.Country)?.ToUpperInvariant();
			var normalizedEmail = NormalizeOptionalText(values.Email);
			var normalizedPassword = string.IsNullOrEmpty(values.Password) ? null : values.Password;
			var normalizedRecovery = NormalizeOptionalText(values.MasterRecoveryEmail);
			var nowUtc = DateTimeOffset.UtcNow;

			AmazonAccountMetadata? syncSnapshot = null;

			lock (_gate)
			{
				EnsureLoadedLocked();
				_knownFolderPaths.Add(normalizedPath);

				var entry = FindExistingLocked(normalizedPath, frn);
				var isEmpty =
					values.DeliveryDate is null &&
					values.ReturnDate is null &&
					values.AccountBalance is null &&
					normalizedStatus is null &&
					normalizedCountry is null &&
					normalizedEmail is null &&
					normalizedPassword is null &&
					normalizedRecovery is null;

				if (isEmpty)
				{
					if (entry is null)
						return;

					RemoveEntryLocked(entry);
					SaveLocked();

					syncSnapshot = new AmazonAccountMetadata
					{
						Path = normalizedPath,
						UpdatedAtUtc = nowUtc,
					};
				}
				else
				{
					if (entry is null)
					{
						entry = new AmazonAccountMetadata
						{
							Path = normalizedPath,
							Frn = frn,
						};
					}
					else
					{
						if (!string.Equals(entry.Path, normalizedPath, StringComparison.OrdinalIgnoreCase))
							_byPath.Remove(entry.Path);

						if (frn is not null && entry.Frn is { } oldFrn && oldFrn != frn.Value)
							_byFrn.Remove(oldFrn);

						entry.Path = normalizedPath;
						if (frn is not null)
							entry.Frn = frn;
					}

					entry.DeliveryDate = values.DeliveryDate;
					entry.ReturnDate = values.ReturnDate;
					entry.AccountBalance = values.AccountBalance;
					entry.AccountStatus = normalizedStatus;
					entry.Country = normalizedCountry;
					entry.Email = normalizedEmail;
					entry.Password = normalizedPassword;
					entry.MasterRecoveryEmail = normalizedRecovery;
					entry.UpdatedAtUtc = nowUtc;

					_byPath[entry.Path] = entry;
					if (entry.Frn is { } activeFrn)
						_byFrn[activeFrn] = entry;

					SaveLocked();
					syncSnapshot = Clone(entry);
				}

				if (syncSnapshot is not null && CanAutoSync())
					QueueDebouncedSyncLocked(syncSnapshot);
			}
		}

		public void UpdatePath(string oldPath, ulong? frn, string? newPath)
		{
			var normalizedOldPath = NormalizePath(oldPath);
			if (string.IsNullOrEmpty(normalizedOldPath))
				return;

			var normalizedNewPath = NormalizePath(newPath);
			List<AmazonAccountMetadata> updatedForSync = [];

			lock (_gate)
			{
				EnsureLoadedLocked();

				var modified = false;
				if (string.IsNullOrEmpty(normalizedNewPath))
				{
					if (_byPath.TryGetValue(normalizedOldPath, out var existing))
					{
						RemoveEntryLocked(existing);
						modified = true;
					}

					var prefix = normalizedOldPath + "\\";
					foreach (var descendant in _byPath.Values.Where(x => x.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray())
					{
						RemoveEntryLocked(descendant);
						modified = true;
					}
				}
				else
				{
					_knownFolderPaths.Add(normalizedNewPath);

					if (FindExistingLocked(normalizedOldPath, frn) is { } entry)
					{
						_byPath.Remove(entry.Path);
						if (entry.Frn is { } oldFrn)
							_byFrn.Remove(oldFrn);

						entry.Path = normalizedNewPath;
						entry.Frn = frn ?? entry.Frn;
						entry.UpdatedAtUtc = DateTimeOffset.UtcNow;
						_byPath[entry.Path] = entry;
						if (entry.Frn is { } activeFrn)
							_byFrn[activeFrn] = entry;

						updatedForSync.Add(Clone(entry));
						modified = true;
					}

					var prefix = normalizedOldPath + "\\";
					var descendants = _byPath.Values.Where(x => x.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
					foreach (var descendant in descendants)
					{
						_byPath.Remove(descendant.Path);
						descendant.Path = normalizedNewPath + descendant.Path[normalizedOldPath.Length..];
						descendant.UpdatedAtUtc = DateTimeOffset.UtcNow;
						_byPath[descendant.Path] = descendant;
						updatedForSync.Add(Clone(descendant));
						modified = true;
					}
				}

				if (modified)
					SaveLocked();

				if (updatedForSync.Count > 0 && CanAutoSync())
				{
					foreach (var item in updatedForSync)
						QueueDebouncedSyncLocked(item);
				}
			}
		}

		public void CopyMetadata(string sourcePath, string destinationPath, ulong? destinationFrn)
		{
			var source = GetMetadata(sourcePath);
			if (source is null || source.IsEmpty)
				return;

			SetMetadata(destinationPath, destinationFrn, source);
		}

		public void ApplyToItem(ListedItem item)
		{
			if (string.IsNullOrEmpty(item.ItemPath))
				return;

			var metadata = GetMetadata(item.ItemPath, item.FileFRN);
			item.SetAmazonMetadata(metadata);
		}

		public async Task<(bool Success, string Message)> PushAllToGoogleSheetAsync(CancellationToken cancellationToken = default)
		{
			if (!TryGetWebhookUrl(out var url, out var error))
				return (false, error);

			List<AmazonSheetRowDto> rows;
			lock (_gate)
			{
				EnsureLoadedLocked();
				rows = [.. _byPath.Values.Select(ToRowDto)];
			}

			if (rows.Count == 0)
			{
				LastSyncStatus = "Nothing to push (local store is empty).";
				return (true, LastSyncStatus);
			}

			var (ok, response, msg) = await PostToWebhookAsync(url, "upsert", rows, cancellationToken);
			LastSyncStatus = ok ? $"Pushed {rows.Count} row(s) at {DateTime.Now:t}" : msg;
			return (ok, LastSyncStatus);
		}

		public async Task<(bool Success, string Message)> PullFromGoogleSheetAsync(IEnumerable<string>? visiblePaths = null, CancellationToken cancellationToken = default)
		{
			if (!TryGetWebhookUrl(out var url, out var error))
				return (false, error);

			if (visiblePaths is not null)
			{
				lock (_gate)
				{
					foreach (var p in visiblePaths)
					{
						var norm = NormalizePath(p);
						if (!string.IsNullOrEmpty(norm))
							_knownFolderPaths.Add(norm);
					}
				}
			}

			try
			{
				var requestUrl = BuildGetUrl(url);
				using var httpResponse = await _httpClient.GetAsync(requestUrl, cancellationToken);
				var body = await httpResponse.Content.ReadAsStringAsync(cancellationToken);

				if (!httpResponse.IsSuccessStatusCode)
				{
					LastSyncStatus = $"Pull failed ({(int)httpResponse.StatusCode})";
					return (false, LastSyncStatus);
				}

				var parsed = JsonSerializer.Deserialize(body, AppJsonSerializerContext.Default.AmazonSheetSyncResponse);
				if (parsed is null || !parsed.Ok)
				{
					LastSyncStatus = parsed?.Error ?? "Invalid response from Google Apps Script.";
					return (false, LastSyncStatus);
				}

				int applied = ApplyRemoteRows(parsed.Rows ?? []);
				LastSyncStatus = $"Pulled {applied} row(s) at {DateTime.Now:t}";
				MetadataSynced?.Invoke(this, EventArgs.Empty);
				return (true, LastSyncStatus);
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Failed to pull Amazon metadata from Google Sheet.");
				LastSyncStatus = $"Pull failed: {ex.Message}";
				return (false, LastSyncStatus);
			}
		}

		public async Task<(bool Success, string Message)> SyncWithGoogleSheetAsync(IEnumerable<string>? visiblePaths = null, CancellationToken cancellationToken = default)
		{
			var push = await PushAllToGoogleSheetAsync(cancellationToken);
			if (!push.Success)
				return push;

			var pull = await PullFromGoogleSheetAsync(visiblePaths, cancellationToken);
			if (!pull.Success)
				return pull;

			LastSyncStatus = $"Synced at {DateTime.Now:t}";
			return (true, LastSyncStatus);
		}

		private bool CanAutoSync()
			=> _layoutSettings.AmazonSheetAutoSync && !string.IsNullOrWhiteSpace(_layoutSettings.AmazonSheetWebhookUrl);

		private bool TryGetWebhookUrl(out string url, out string error)
		{
			url = _layoutSettings.AmazonSheetWebhookUrl.Trim();
			if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
			{
				error = "Set a valid Google Apps Script Web App URL in Settings → Layout → Google Sheets sync.";
				LastSyncStatus = error;
				return false;
			}

			error = string.Empty;
			return true;
		}

		private string BuildGetUrl(string baseUrl)
		{
			var secret = _layoutSettings.AmazonSheetSecret.Trim();
			if (string.IsNullOrEmpty(secret))
				return baseUrl;

			var sep = baseUrl.Contains('?') ? "&" : "?";
			return $"{baseUrl}{sep}secret={Uri.EscapeDataString(secret)}";
		}

		private void QueueDebouncedSyncLocked(AmazonAccountMetadata snapshot)
		{
			_pendingSyncByPath[snapshot.Path] = snapshot;
			_debounceCts?.Cancel();
			_debounceCts?.Dispose();
			_debounceCts = new CancellationTokenSource();
			var token = _debounceCts.Token;

			_ = Task.Run(async () =>
			{
				try
				{
					await Task.Delay(SyncDebounceDelay, token);
					await FlushPendingSyncAsync(token);
				}
				catch (OperationCanceledException)
				{
				}
			}, token);
		}

		private async Task FlushPendingSyncAsync(CancellationToken cancellationToken)
		{
			if (!TryGetWebhookUrl(out var url, out _))
				return;

			List<AmazonSheetRowDto> batch;
			lock (_gate)
			{
				if (_pendingSyncByPath.Count == 0)
					return;

				batch = [.. _pendingSyncByPath.Values.Select(ToRowDto)];
				_pendingSyncByPath.Clear();
			}

			var (ok, _, msg) = await PostToWebhookAsync(url, "upsert", batch, cancellationToken);
			LastSyncStatus = ok ? $"Auto-synced {batch.Count} row(s) at {DateTime.Now:t}" : msg;
		}

		private async Task<(bool Ok, AmazonSheetSyncResponse? Response, string Message)> PostToWebhookAsync(
			string url,
			string action,
			List<AmazonSheetRowDto> rows,
			CancellationToken cancellationToken)
		{
			try
			{
				var payload = new AmazonSheetSyncRequest
				{
					Secret = NormalizeOptionalText(_layoutSettings.AmazonSheetSecret),
					Action = action,
					Rows = rows,
				};

				var json = JsonSerializer.Serialize(payload, AppJsonSerializerContext.Default.AmazonSheetSyncRequest);
				using var content = new StringContent(json, Encoding.UTF8, "application/json");
				using var response = await _httpClient.PostAsync(url, content, cancellationToken);
				var body = await response.Content.ReadAsStringAsync(cancellationToken);

				if (!response.IsSuccessStatusCode)
					return (false, null, $"Sync failed ({(int)response.StatusCode})");

				var parsed = JsonSerializer.Deserialize(body, AppJsonSerializerContext.Default.AmazonSheetSyncResponse);
				if (parsed is null || !parsed.Ok)
					return (false, parsed, parsed?.Error ?? "Google Apps Script returned an error.");

				return (true, parsed, "OK");
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Failed to push Amazon metadata to Google Sheet.");
				return (false, null, $"Sync failed: {ex.Message}");
			}
		}

		private int ApplyRemoteRows(List<AmazonSheetRowDto> remoteRows)
		{
			int updatedCount = 0;

			lock (_gate)
			{
				EnsureLoadedLocked();

				var pathByFolderName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
				foreach (var knownPath in _knownFolderPaths)
				{
					var name = IO.Path.GetFileName(knownPath);
					if (!string.IsNullOrEmpty(name))
						pathByFolderName[name] = knownPath;
				}
				foreach (var existingPath in _byPath.Keys)
				{
					var name = IO.Path.GetFileName(existingPath);
					if (!string.IsNullOrEmpty(name) && !pathByFolderName.ContainsKey(name))
						pathByFolderName[name] = existingPath;
				}

				bool modified = false;
				foreach (var row in remoteRows)
				{
					var targetPath = NormalizePath(row.FolderPath);
					if (string.IsNullOrEmpty(targetPath) || !_byPath.ContainsKey(targetPath) && !_knownFolderPaths.Contains(targetPath))
					{
						var folderName = NormalizeOptionalText(row.FolderName);
						if (!string.IsNullOrEmpty(folderName) && pathByFolderName.TryGetValue(folderName, out var matchedPath))
							targetPath = matchedPath;
					}

					if (string.IsNullOrEmpty(targetPath))
						continue;

					var deliveryDate = ParseRemoteDate(row.DeliveryDate);
					var returnDate = ParseRemoteDate(row.ReturnDate);
					var balance = ParseRemoteBalance(row.AccountBalance);
					var status = NormalizeOptionalText(row.AccountStatus);
					var country = NormalizeOptionalText(row.Country)?.ToUpperInvariant();
					var email = NormalizeOptionalText(row.Email);
					var password = string.IsNullOrEmpty(row.Password) ? null : row.Password;
					var recovery = NormalizeOptionalText(row.MasterRecoveryEmail);

					var isEmpty =
						deliveryDate is null &&
						returnDate is null &&
						balance is null &&
						status is null &&
						country is null &&
						email is null &&
						password is null &&
						recovery is null;

					if (isEmpty)
					{
						if (_byPath.TryGetValue(targetPath, out var existing))
						{
							RemoveEntryLocked(existing);
							modified = true;
							updatedCount++;
						}
						continue;
					}

					if (!_byPath.TryGetValue(targetPath, out var entry))
					{
						entry = new AmazonAccountMetadata { Path = targetPath };
						_byPath[targetPath] = entry;
					}

					entry.DeliveryDate = deliveryDate;
					entry.ReturnDate = returnDate;
					entry.AccountBalance = balance;
					entry.AccountStatus = status;
					entry.Country = country;
					entry.Email = email;
					entry.Password = password;
					entry.MasterRecoveryEmail = recovery;
					entry.UpdatedAtUtc = DateTimeOffset.TryParse(row.UpdatedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts)
						? ts
						: DateTimeOffset.UtcNow;

					modified = true;
					updatedCount++;
				}

				if (modified)
					SaveLocked();
			}

			return updatedCount;
		}

		private static AmazonSheetRowDto ToRowDto(AmazonAccountMetadata entry)
		{
			var folderName = IO.Path.GetFileName(entry.Path);
			if (string.IsNullOrEmpty(folderName))
				folderName = entry.Path;

			var expectedRr = entry.ReturnDate?.AddDays(30);
			int? daysLeft = expectedRr is { } rr ? (rr.Date - DateTimeOffset.Now.Date).Days : null;

			return new AmazonSheetRowDto
			{
				FolderName = folderName,
				FolderPath = entry.Path,
				Country = entry.Country,
				AccountStatus = entry.AccountStatus,
				DeliveryDate = entry.DeliveryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
				ReturnDate = entry.ReturnDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
				ExpectedRrDate = expectedRr?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
				DaysLeft = daysLeft,
				AccountBalance = entry.AccountBalance?.ToString("0.00", CultureInfo.InvariantCulture),
				Email = entry.Email,
				Password = entry.Password,
				MasterRecoveryEmail = entry.MasterRecoveryEmail,
				UpdatedAtUtc = (entry.UpdatedAtUtc ?? DateTimeOffset.UtcNow).ToString("o", CultureInfo.InvariantCulture),
			};
		}

		private AmazonAccountMetadata? FindExistingLocked(string normalizedPath, ulong? frn)
		{
			if (_byPath.TryGetValue(normalizedPath, out var byPathEntry))
				return byPathEntry;

			if (frn is not null && _byFrn.TryGetValue(frn.Value, out var byFrnEntry))
				return byFrnEntry;

			return null;
		}

		private void RemoveEntryLocked(AmazonAccountMetadata entry)
		{
			if (!string.IsNullOrEmpty(entry.Path))
				_byPath.Remove(entry.Path);

			if (entry.Frn is { } frn)
				_byFrn.Remove(frn);
		}

		private void EnsureLoadedLocked()
		{
			if (_isLoaded)
				return;

			_isLoaded = true;

			try
			{
				if (!IO.File.Exists(_storagePath))
					return;

				var json = IO.File.ReadAllText(_storagePath);
				if (string.IsNullOrWhiteSpace(json))
					return;

				var entries = JsonSerializer.Deserialize(json, AppJsonSerializerContext.Default.ListAmazonAccountMetadata);
				if (entries is null)
					return;

				foreach (var entry in entries)
				{
					var normalized = NormalizePath(entry.Path);
					if (string.IsNullOrEmpty(normalized) || entry.IsEmpty)
						continue;

					entry.Path = normalized;
					_byPath[normalized] = entry;
					if (entry.Frn is { } frn)
						_byFrn[frn] = entry;
				}
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Failed to load Amazon account metadata store.");
			}
		}

		private void SaveLocked()
		{
			try
			{
				var directory = IO.Path.GetDirectoryName(_storagePath);
				if (!string.IsNullOrEmpty(directory))
					IO.Directory.CreateDirectory(directory);

				var tempPath = _storagePath + ".tmp";
				var json = JsonSerializer.Serialize(_byPath.Values.ToList(), AppJsonSerializerContext.Default.ListAmazonAccountMetadata);
				IO.File.WriteAllText(tempPath, json);
				IO.File.Move(tempPath, _storagePath, overwrite: true);
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Failed to persist Amazon account metadata store.");
			}
		}

		private static DateTimeOffset? ParseRemoteDate(string? value)
		{
			if (string.IsNullOrWhiteSpace(value))
				return null;

			if (DateTimeOffset.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed) ||
				DateTimeOffset.TryParse(value.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out parsed))
			{
				return new DateTimeOffset(parsed.Date, TimeSpan.Zero);
			}

			return null;
		}

		private static decimal? ParseRemoteBalance(string? value)
		{
			if (string.IsNullOrWhiteSpace(value))
				return null;

			if (decimal.TryParse(value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ||
				decimal.TryParse(value.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out parsed))
			{
				return parsed;
			}

			return null;
		}

		private static string? NormalizeOptionalText(string? value)
			=> string.IsNullOrWhiteSpace(value) ? null : value.Trim();

		private static string NormalizePath(string? path)
		{
			if (string.IsNullOrWhiteSpace(path))
				return string.Empty;

			var trimmed = path.Trim().Replace('/', '\\');
			return trimmed.Length > 3 ? trimmed.TrimEnd('\\') : trimmed;
		}

		private static AmazonAccountMetadata Clone(AmazonAccountMetadata entry) => new()
		{
			Path = entry.Path,
			Frn = entry.Frn,
			DeliveryDate = entry.DeliveryDate,
			ReturnDate = entry.ReturnDate,
			AccountBalance = entry.AccountBalance,
			AccountStatus = entry.AccountStatus,
			Country = entry.Country,
			Email = entry.Email,
			Password = entry.Password,
			MasterRecoveryEmail = entry.MasterRecoveryEmail,
			UpdatedAtUtc = entry.UpdatedAtUtc,
		};
	}
}
