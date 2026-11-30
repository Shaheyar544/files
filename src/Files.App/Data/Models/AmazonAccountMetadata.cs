// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Data.Models
{
	public sealed class AmazonAccountMetadata
	{
		public string Path { get; set; } = string.Empty;

		public ulong? Frn { get; set; }

		public DateTimeOffset? DeliveryDate { get; set; }

		public DateTimeOffset? ReturnDate { get; set; }

		public decimal? AccountBalance { get; set; }

		public string? AccountStatus { get; set; }

		public string? Country { get; set; }

		public string? Email { get; set; }

		public string? Password { get; set; }

		public string? MasterRecoveryEmail { get; set; }

		public DateTimeOffset? UpdatedAtUtc { get; set; }

		[JsonIgnore]
		public bool IsEmpty =>
			DeliveryDate is null &&
			ReturnDate is null &&
			AccountBalance is null &&
			string.IsNullOrWhiteSpace(AccountStatus) &&
			string.IsNullOrWhiteSpace(Country) &&
			string.IsNullOrWhiteSpace(Email) &&
			string.IsNullOrWhiteSpace(Password) &&
			string.IsNullOrWhiteSpace(MasterRecoveryEmail);
	}

	public sealed class AmazonSheetRowDto
	{
		public string FolderName { get; set; } = string.Empty;

		public string FolderPath { get; set; } = string.Empty;

		public string? Country { get; set; }

		public string? AccountStatus { get; set; }

		public string? DeliveryDate { get; set; }

		public string? ReturnDate { get; set; }

		public string? ExpectedRrDate { get; set; }

		public int? DaysLeft { get; set; }

		public string? AccountBalance { get; set; }

		public string? Email { get; set; }

		public string? Password { get; set; }

		public string? MasterRecoveryEmail { get; set; }

		public string? UpdatedAtUtc { get; set; }
	}

	public sealed class AmazonSheetSyncRequest
	{
		public string? Secret { get; set; }

		public string Action { get; set; } = "upsert";

		public List<AmazonSheetRowDto> Rows { get; set; } = [];
	}

	public sealed class AmazonSheetSyncResponse
	{
		[JsonPropertyName("ok")]
		public bool Ok { get; set; }

		[JsonPropertyName("error")]
		public string? Error { get; set; }

		[JsonPropertyName("updated")]
		public int Updated { get; set; }

		[JsonPropertyName("rows")]
		public List<AmazonSheetRowDto>? Rows { get; set; }
	}

	public enum AmazonReturnUrgency
	{
		None = 0,
		Upcoming = 1,
		Overdue = 2,
	}
}
