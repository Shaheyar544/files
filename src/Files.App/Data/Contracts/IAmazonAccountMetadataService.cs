// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Contracts
{
	public interface IAmazonAccountMetadataService
	{
		event EventHandler? MetadataSynced;

		string LastSyncStatus { get; }

		AmazonAccountMetadata? GetMetadata(string? path, ulong? frn = null);

		void SetMetadata(string path, ulong? frn, AmazonAccountMetadata values);

		void UpdatePath(string oldPath, ulong? frn, string? newPath);

		void CopyMetadata(string sourcePath, string destinationPath, ulong? destinationFrn);

		void ApplyToItem(ListedItem item);

		Task<(bool Success, string Message)> PushAllToGoogleSheetAsync(CancellationToken cancellationToken = default);

		Task<(bool Success, string Message)> PullFromGoogleSheetAsync(IEnumerable<string>? visiblePaths = null, CancellationToken cancellationToken = default);

		Task<(bool Success, string Message)> SyncWithGoogleSheetAsync(IEnumerable<string>? visiblePaths = null, CancellationToken cancellationToken = default);
	}
}
