// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.Serialization
{
	[JsonSerializable(typeof(PaneNavigationArguments))]
	[JsonSerializable(typeof(TaggedFile[]))]
	[JsonSerializable(typeof(List<TaggedFile>))]
	[JsonSerializable(typeof(LayoutPreferencesDatabaseItem[]))]
	[JsonSerializable(typeof(List<LayoutPreferencesDatabaseItem>))]
	[JsonSerializable(typeof(LayoutPreferencesItem))]
	[JsonSerializable(typeof(List<ViewModels.Properties.FileProperty>))]
	[JsonSerializable(typeof(List<AmazonAccountMetadata>))]
	[JsonSerializable(typeof(AmazonAccountMetadata[]))]
	[JsonSerializable(typeof(AmazonSheetRowDto))]
	[JsonSerializable(typeof(List<AmazonSheetRowDto>))]
	[JsonSerializable(typeof(AmazonSheetSyncRequest))]
	[JsonSerializable(typeof(AmazonSheetSyncResponse))]
	internal sealed partial class AppJsonSerializerContext : JsonSerializerContext
	{
	}
}
