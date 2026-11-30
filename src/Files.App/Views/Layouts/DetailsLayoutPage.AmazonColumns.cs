// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.WinUI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Globalization;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Text;
using WinRT;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Files.App.Views.Layouts
{
	public sealed partial class DetailsLayoutPage
	{
		private enum AmazonColumnKind
		{
			DeliveryDate,
			ReturnDate,
			ExpectedRrDate,
			AccountBalance,
			AccountStatus,
			Country,
			Email,
			Password,
			MasterRecoveryEmail,
		}

		private enum AmazonBadgeTone
		{
			None,
			Green,
			Red,
			Amber,
			Blue,
			Neutral,
		}

		private sealed record AmazonEditSession(
			ListedItem Item,
			AmazonColumnKind Kind,
			Grid CellGrid,
			TextBox EditorTextBox,
			UIElement DisplayElement,
			UIElement EditorContainer);

		private static readonly string[] DateParseFormats =
		[
			"yyyy-MM-dd",
			"dd MMM yyyy",
			"d MMM yyyy",
			"dd/MM/yyyy",
			"d/M/yyyy",
			"MM/dd/yyyy",
			"M/d/yyyy",
		];

		private static readonly string[] AccountStatusOptions =
		[
			"Digital Purchase Active",
			"Active",
			"Closed",
		];

		private static readonly string[] CountryCodeOptions =
		[
			"UK",
			"UAE",
			"SA",
			"IT",
			"US",
			"DE",
			"FR",
			"ES",
			"CA",
			"JP",
			"IN",
			"AU",
		];

		private static readonly AmazonColumnKind[] AllAmazonColumnKinds =
		[
			AmazonColumnKind.DeliveryDate,
			AmazonColumnKind.ReturnDate,
			AmazonColumnKind.ExpectedRrDate,
			AmazonColumnKind.AccountBalance,
			AmazonColumnKind.AccountStatus,
			AmazonColumnKind.Country,
			AmazonColumnKind.Email,
			AmazonColumnKind.Password,
			AmazonColumnKind.MasterRecoveryEmail,
		];

		private static readonly AmazonColumnKind[] EditableTabOrder =
		[
			AmazonColumnKind.DeliveryDate,
			AmazonColumnKind.ReturnDate,
			AmazonColumnKind.AccountBalance,
			AmazonColumnKind.Email,
			AmazonColumnKind.Password,
			AmazonColumnKind.MasterRecoveryEmail,
		];

		private AmazonEditSession? _activeAmazonEdit;
		private bool _isAmazonCalendarFlyoutOpen;
		private DispatcherQueueTimer? _amazonCounterTimer;
		private IAmazonAccountMetadataService? _subscribedAmazonService;

		private void StartAmazonCounterTimer()
		{
			_amazonCounterTimer ??= DispatcherQueue.CreateTimer();
			_amazonCounterTimer.Interval = TimeSpan.FromMinutes(15);
			_amazonCounterTimer.IsRepeating = true;
			_amazonCounterTimer.Tick -= AmazonCounterTimer_Tick;
			_amazonCounterTimer.Tick += AmazonCounterTimer_Tick;
			_amazonCounterTimer.Start();
		}

		private void StopAmazonCounterTimer()
		{
			if (_amazonCounterTimer is null)
				return;

			_amazonCounterTimer.Stop();
			_amazonCounterTimer.Tick -= AmazonCounterTimer_Tick;
		}

		private void SubscribeAmazonSyncEvents()
		{
			var service = Ioc.Default.GetService<IAmazonAccountMetadataService>();
			if (service is null || ReferenceEquals(_subscribedAmazonService, service))
				return;

			UnsubscribeAmazonSyncEvents();
			_subscribedAmazonService = service;
			_subscribedAmazonService.MetadataSynced += AmazonMetadataService_MetadataSynced;
		}

		private void UnsubscribeAmazonSyncEvents()
		{
			if (_subscribedAmazonService is null)
				return;

			_subscribedAmazonService.MetadataSynced -= AmazonMetadataService_MetadataSynced;
			_subscribedAmazonService = null;
		}

		private void AmazonMetadataService_MetadataSynced(object? sender, EventArgs e)
		{
			if (DispatcherQueue.HasThreadAccess)
				ReloadVisibleItemsAmazonMetadata();
			else
				DispatcherQueue.TryEnqueue(ReloadVisibleItemsAmazonMetadata);
		}

		private void ReloadVisibleItemsAmazonMetadata()
		{
			if (_subscribedAmazonService is null || ParentShellPageInstance?.ShellViewModel?.FilesAndFolders is not { } items)
				return;

			foreach (var item in items)
				_subscribedAmazonService.ApplyToItem(item);

			RefreshVisibleAmazonBadges();
		}

		private void AmazonCounterTimer_Tick(DispatcherQueueTimer sender, object args)
		{
			RefreshVisibleAmazonBadges();
		}

		private static bool TryParseColumnKind(object? tag, out AmazonColumnKind kind)
		{
			if (tag is string text && Enum.TryParse(text, out kind))
				return true;

			kind = default;
			return false;
		}

		private static (string EditorContainerName, string TextBoxName, string DisplayName, string EditIconName, string BadgeName, string TextBlockName, string CopyButtonName) GetCellElementNames(AmazonColumnKind kind) => kind switch
		{
			AmazonColumnKind.DeliveryDate => ("DeliveryDateEditorGrid", "DeliveryDateTextBox", "DeliveryDateBadge", "DeliveryDateEditIcon", "DeliveryDateBadge", "DeliveryDateTextBlock", string.Empty),
			AmazonColumnKind.ReturnDate => ("ReturnDateEditorGrid", "ReturnDateTextBox", "ReturnDateBadge", "ReturnDateEditIcon", "ReturnDateBadge", "ReturnDateTextBlock", string.Empty),
			AmazonColumnKind.ExpectedRrDate => (string.Empty, string.Empty, "ExpectedRrDateBadge", string.Empty, "ExpectedRrDateBadge", "ExpectedRrDateTextBlock", string.Empty),
			AmazonColumnKind.AccountBalance => ("AccountBalanceTextBox", "AccountBalanceTextBox", "AccountBalanceBadge", "AccountBalanceEditIcon", "AccountBalanceBadge", "AccountBalanceTextBlock", string.Empty),
			AmazonColumnKind.AccountStatus => (string.Empty, string.Empty, "AccountStatusBadge", "AccountStatusEditIcon", "AccountStatusBadge", "AccountStatusTextBlock", string.Empty),
			AmazonColumnKind.Country => (string.Empty, string.Empty, "CountryBadge", "CountryEditIcon", "CountryBadge", "CountryTextBlock", string.Empty),
			AmazonColumnKind.Email => ("EmailTextBox", "EmailTextBox", "EmailTextBlock", "EmailEditIcon", string.Empty, "EmailTextBlock", "EmailCopyButton"),
			AmazonColumnKind.Password => ("PasswordTextBox", "PasswordTextBox", "PasswordTextBlock", "PasswordEditIcon", string.Empty, "PasswordTextBlock", "PasswordCopyButton"),
			AmazonColumnKind.MasterRecoveryEmail => ("MasterRecoveryEmailTextBox", "MasterRecoveryEmailTextBox", "MasterRecoveryEmailTextBlock", "MasterRecoveryEmailEditIcon", string.Empty, "MasterRecoveryEmailTextBlock", "MasterRecoveryEmailCopyButton"),
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
		};

		private static string GetCellGridName(AmazonColumnKind kind) => kind switch
		{
			AmazonColumnKind.DeliveryDate => "ItemDeliveryDateGrid",
			AmazonColumnKind.ReturnDate => "ItemReturnDateGrid",
			AmazonColumnKind.ExpectedRrDate => "ItemExpectedRrDateGrid",
			AmazonColumnKind.AccountBalance => "ItemAccountBalanceGrid",
			AmazonColumnKind.AccountStatus => "ItemAccountStatusGrid",
			AmazonColumnKind.Country => "ItemCountryGrid",
			AmazonColumnKind.Email => "ItemEmailGrid",
			AmazonColumnKind.Password => "ItemPasswordGrid",
			AmazonColumnKind.MasterRecoveryEmail => "ItemMasterRecoveryEmailGrid",
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
		};

		private static bool IsModifierPressed()
		{
			var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
			var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
			return ctrl || shift;
		}

		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void AmazonCell_PointerEntered(object sender, PointerRoutedEventArgs e)
		{
			if (sender is Grid cell && TryParseColumnKind(cell.Tag, out var kind))
			{
				var (_, _, _, editIconName, _, _, copyButtonName) = GetCellElementNames(kind);
				var isEditingThisCell = _activeAmazonEdit?.CellGrid == cell;
				if (!isEditingThisCell && !string.IsNullOrEmpty(editIconName) && cell.FindDescendant(editIconName) is UIElement icon)
					icon.Visibility = Visibility.Visible;

				if (!isEditingThisCell && !string.IsNullOrEmpty(copyButtonName) && cell.FindDescendant(copyButtonName) is UIElement copyBtn && cell.DataContext is ListedItem item)
				{
					var hasText = !string.IsNullOrEmpty(GetCopyValue(item, kind));
					copyBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
				}
			}
		}

		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void AmazonCell_PointerExited(object sender, PointerRoutedEventArgs e)
		{
			if (sender is Grid cell && TryParseColumnKind(cell.Tag, out var kind))
			{
				var (_, _, _, editIconName, _, _, copyButtonName) = GetCellElementNames(kind);
				if (!string.IsNullOrEmpty(editIconName) && cell.FindDescendant(editIconName) is UIElement icon)
					icon.Visibility = Visibility.Collapsed;
				if (!string.IsNullOrEmpty(copyButtonName) && cell.FindDescendant(copyButtonName) is UIElement copyBtn)
					copyBtn.Visibility = Visibility.Collapsed;
			}
		}

		[DynamicWindowsRuntimeCast(typeof(Button))]
		private void AmazonCopyButton_Click(object sender, RoutedEventArgs e)
		{
			if (sender is not Button button || !TryParseColumnKind(button.Tag, out var kind) || button.DataContext is not ListedItem item)
				return;

			var text = GetCopyValue(item, kind);
			if (string.IsNullOrEmpty(text))
				return;

			var dataPackage = new DataPackage();
			dataPackage.SetText(text);
			Clipboard.SetContent(dataPackage);
		}

		private static string? GetCopyValue(ListedItem item, AmazonColumnKind kind) => kind switch
		{
			AmazonColumnKind.Email => item.AmazonEmail,
			AmazonColumnKind.Password => item.AmazonPassword,
			AmazonColumnKind.MasterRecoveryEmail => item.AmazonMasterRecoveryEmail,
			_ => null,
		};

		private void AmazonCell_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			e.Handled = true;
		}

		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void AmazonCell_Tapped(object sender, TappedRoutedEventArgs e)
		{
			if (IsModifierPressed())
				return;

			if (sender is not Grid cell || !TryParseColumnKind(cell.Tag, out var kind) || cell.DataContext is not ListedItem item)
				return;

			e.Handled = true;

			if (_activeAmazonEdit is not null)
			{
				if (_activeAmazonEdit.CellGrid == cell)
					return;

				CommitActiveAmazonEdit();
			}

			BeginAmazonEdit(item, kind, cell);
		}

		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void AmazonDropdownCell_Tapped(object sender, TappedRoutedEventArgs e)
		{
			if (IsModifierPressed())
				return;

			if (sender is not Grid cell || !TryParseColumnKind(cell.Tag, out var kind) || cell.DataContext is not ListedItem item)
				return;

			e.Handled = true;
			CommitActiveAmazonEdit();

			if (kind == AmazonColumnKind.AccountStatus)
				ShowAccountStatusFlyout(cell, item);
			else if (kind == AmazonColumnKind.Country)
				ShowCountryFlyout(cell, item);
		}

		private void ShowAccountStatusFlyout(Grid cell, ListedItem item)
		{
			var flyout = new MenuFlyout
			{
				Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
			};

			void SaveStatus(string? status)
			{
				var updated = item.ToAmazonMetadata();
				updated.AccountStatus = status;
				item.SaveAmazonMetadata(updated);
				UpdateAmazonCellBadge(cell, AmazonColumnKind.AccountStatus, item);
			}

			foreach (var status in AccountStatusOptions)
			{
				var menuItem = new ToggleMenuFlyoutItem
				{
					Text = status,
					IsChecked = string.Equals(item.AmazonAccountStatus, status, StringComparison.OrdinalIgnoreCase),
				};
				menuItem.Click += (_, _) => SaveStatus(status);
				flyout.Items.Add(menuItem);
			}

			flyout.Items.Add(new MenuFlyoutSeparator());

			var clearItem = new MenuFlyoutItem
			{
				Text = Strings.Clear.GetLocalizedResource(),
			};
			clearItem.Click += (_, _) => SaveStatus(null);
			flyout.Items.Add(clearItem);

			flyout.ShowAt(cell);
		}

		private void ShowCountryFlyout(Grid cell, ListedItem item)
		{
			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
			};

			void ApplyCountry(string? code)
			{
				var updated = item.ToAmazonMetadata();
				updated.Country = string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
				item.SaveAmazonMetadata(updated);
				UpdateAmazonCellBadge(cell, AmazonColumnKind.Country, item);
				flyout.Hide();
			}

			var grid = new Grid
			{
				RowSpacing = 4,
				ColumnSpacing = 4,
			};
			for (int c = 0; c < 4; c++)
				grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });

			int rows = (CountryCodeOptions.Length + 3) / 4;
			for (int r = 0; r < rows; r++)
				grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

			for (int i = 0; i < CountryCodeOptions.Length; i++)
			{
				var code = CountryCodeOptions[i];
				var isCurrent = string.Equals(item.AmazonCountry, code, StringComparison.OrdinalIgnoreCase);
				var btn = new Button
				{
					Content = code,
					HorizontalAlignment = HorizontalAlignment.Stretch,
					Padding = new Thickness(4, 5, 4, 5),
					FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
				};
				if (isCurrent && GetThemeBrush("SystemFillColorAttentionBackgroundBrush") is { } activeBg)
					btn.Background = activeBg;

				btn.Click += (_, _) => ApplyCountry(code);
				Grid.SetRow(btn, i / 4);
				Grid.SetColumn(btn, i % 4);
				grid.Children.Add(btn);
			}

			var customBox = new TextBox
			{
				PlaceholderText = "Code (e.g. EG)",
				Text = item.AmazonCountry ?? string.Empty,
				MaxLength = 8,
				Width = 130,
			};
			customBox.KeyDown += (_, args) =>
			{
				if (args.Key == VirtualKey.Enter)
				{
					args.Handled = true;
					ApplyCountry(customBox.Text);
				}
			};

			var clearBtn = new Button
			{
				Content = Strings.Clear.GetLocalizedResource(),
			};
			clearBtn.Click += (_, _) => ApplyCountry(null);

			var customRow = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Spacing = 6,
			};
			customRow.Children.Add(customBox);
			customRow.Children.Add(clearBtn);

			var root = new StackPanel { Spacing = 8 };
			root.Children.Add(grid);
			root.Children.Add(customRow);

			flyout.Content = root;
			flyout.ShowAt(cell);
		}

		private void BeginAmazonEdit(ListedItem item, AmazonColumnKind kind, Grid cell)
		{
			if (IsRenamingItem)
				return;

			var (editorContainerName, textBoxName, displayName, editIconName, _, _, copyButtonName) = GetCellElementNames(kind);
			if (string.IsNullOrEmpty(textBoxName) ||
				cell.FindDescendant(textBoxName) is not TextBox textBox ||
				cell.FindDescendant(editorContainerName) is not UIElement editorContainer ||
				cell.FindDescendant(displayName) is not UIElement displayElement)
			{
				return;
			}

			if (!string.IsNullOrEmpty(editIconName) && cell.FindDescendant(editIconName) is UIElement icon)
				icon.Visibility = Visibility.Collapsed;
			if (!string.IsNullOrEmpty(copyButtonName) && cell.FindDescendant(copyButtonName) is UIElement copyBtn)
				copyBtn.Visibility = Visibility.Collapsed;

			textBox.Text = kind switch
			{
				AmazonColumnKind.DeliveryDate => item.AmazonDeliveryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
				AmazonColumnKind.ReturnDate => item.AmazonReturnDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
				AmazonColumnKind.AccountBalance => item.AmazonAccountBalance?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty,
				AmazonColumnKind.Email => item.AmazonEmail ?? string.Empty,
				AmazonColumnKind.Password => item.AmazonPassword ?? string.Empty,
				AmazonColumnKind.MasterRecoveryEmail => item.AmazonMasterRecoveryEmail ?? string.Empty,
				_ => string.Empty,
			};

			displayElement.Visibility = Visibility.Collapsed;
			editorContainer.Visibility = Visibility.Visible;

			_activeAmazonEdit = new AmazonEditSession(item, kind, cell, textBox, displayElement, editorContainer);

			textBox.Focus(FocusState.Pointer);
			textBox.SelectAll();
		}

		private void CommitActiveAmazonEdit()
		{
			if (_activeAmazonEdit is not { } session)
				return;

			var rawText = session.EditorTextBox.Text;
			var trimmedText = rawText.Trim();
			var item = session.Item;
			var updated = item.ToAmazonMetadata();
			var shouldSave = true;

			switch (session.Kind)
			{
				case AmazonColumnKind.DeliveryDate:
					if (string.IsNullOrEmpty(trimmedText))
						updated.DeliveryDate = null;
					else if (TryParseAmazonDate(trimmedText, out var deliveryDate))
						updated.DeliveryDate = deliveryDate;
					else
						shouldSave = false;
					break;

				case AmazonColumnKind.ReturnDate:
					if (string.IsNullOrEmpty(trimmedText))
						updated.ReturnDate = null;
					else if (TryParseAmazonDate(trimmedText, out var returnDate))
						updated.ReturnDate = returnDate;
					else
						shouldSave = false;
					break;

				case AmazonColumnKind.AccountBalance:
					if (string.IsNullOrEmpty(trimmedText))
						updated.AccountBalance = null;
					else if (TryParseAmazonBalance(trimmedText, out var balance))
						updated.AccountBalance = balance;
					else
						shouldSave = false;
					break;

				case AmazonColumnKind.Email:
					updated.Email = string.IsNullOrEmpty(trimmedText) ? null : trimmedText;
					break;

				case AmazonColumnKind.Password:
					updated.Password = string.IsNullOrEmpty(rawText) ? null : rawText;
					break;

				case AmazonColumnKind.MasterRecoveryEmail:
					updated.MasterRecoveryEmail = string.IsNullOrEmpty(trimmedText) ? null : trimmedText;
					break;
			}

			if (shouldSave)
				item.SaveAmazonMetadata(updated);

			CloseAmazonEditSession(session);
		}

		private void CancelActiveAmazonEdit()
		{
			if (_activeAmazonEdit is not { } session)
				return;

			_isAmazonCalendarFlyoutOpen = false;
			CloseAmazonEditSession(session);
		}

		[DynamicWindowsRuntimeCast(typeof(SelectorItem))]
		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void CloseAmazonEditSession(AmazonEditSession session)
		{
			session.EditorContainer.Visibility = Visibility.Collapsed;
			session.DisplayElement.Visibility = Visibility.Visible;

			if (ReferenceEquals(_activeAmazonEdit, session))
				_activeAmazonEdit = null;

			UpdateAmazonCellBadge(session.CellGrid, session.Kind, session.Item);

			// ReturnDate also updates ExpectedRrDate on the same row.
			if (session.Kind == AmazonColumnKind.ReturnDate &&
				FileList.ContainerFromItem(session.Item) is SelectorItem container &&
				container.FindDescendant(GetCellGridName(AmazonColumnKind.ExpectedRrDate)) is Grid rrCell)
			{
				UpdateAmazonCellBadge(rrCell, AmazonColumnKind.ExpectedRrDate, session.Item);
			}
		}

		[DynamicWindowsRuntimeCast(typeof(TextBox))]
		private void AmazonEditorTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (_activeAmazonEdit is not { } session || !ReferenceEquals(sender, session.EditorTextBox))
				return;

			if (e.Key == VirtualKey.Enter)
			{
				e.Handled = true;
				CommitActiveAmazonEdit();
				FileList.Focus(FocusState.Programmatic);
			}
			else if (e.Key == VirtualKey.Escape)
			{
				e.Handled = true;
				CancelActiveAmazonEdit();
				FileList.Focus(FocusState.Programmatic);
			}
			else if (e.Key == VirtualKey.Tab)
			{
				e.Handled = true;
				var isShift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
				var currentItem = session.Item;
				var nextKind = GetNextEditableColumn(session.Kind, isShift);

				CommitActiveAmazonEdit();

				if (nextKind is { } targetKind &&
					FileList.ContainerFromItem(currentItem) is SelectorItem container &&
					container.FindDescendant(GetCellGridName(targetKind)) is Grid targetCell)
				{
					BeginAmazonEdit(currentItem, targetKind, targetCell);
				}
			}
		}

		private AmazonColumnKind? GetNextEditableColumn(AmazonColumnKind current, bool reverse)
		{
			var index = Array.IndexOf(EditableTabOrder, current);
			if (index < 0)
				return null;

			var step = reverse ? -1 : 1;
			for (var i = index + step; i >= 0 && i < EditableTabOrder.Length; i += step)
			{
				var candidate = EditableTabOrder[i];
				var columnId = candidate switch
				{
					AmazonColumnKind.DeliveryDate => DetailsLayoutColumnIds.DeliveryDate,
					AmazonColumnKind.ReturnDate => DetailsLayoutColumnIds.ReturnDate,
					AmazonColumnKind.AccountBalance => DetailsLayoutColumnIds.AccountBalance,
					AmazonColumnKind.Email => DetailsLayoutColumnIds.Email,
					AmazonColumnKind.Password => DetailsLayoutColumnIds.Password,
					AmazonColumnKind.MasterRecoveryEmail => DetailsLayoutColumnIds.MasterRecoveryEmail,
					_ => null,
				};

				if (columnId is not null && ColumnsViewModel.IsColumnVisible(columnId))
					return candidate;
			}

			return null;
		}

		[DynamicWindowsRuntimeCast(typeof(DependencyObject))]
		private void AmazonEditorTextBox_LostFocus(object sender, RoutedEventArgs e)
		{
			if (_isAmazonCalendarFlyoutOpen || _activeAmazonEdit is not { } session || !ReferenceEquals(sender, session.EditorTextBox))
				return;

			var xamlRoot = XamlRoot ?? MainWindow.Instance.Content?.XamlRoot;
			var focused = xamlRoot is not null ? FocusManager.GetFocusedElement(xamlRoot) as DependencyObject : null;
			if (focused is not null && IsDescendantOf(focused, session.CellGrid))
				return;

			CommitActiveAmazonEdit();
		}

		[DynamicWindowsRuntimeCast(typeof(Button))]
		private void AmazonCalendarButton_Click(object sender, RoutedEventArgs e)
		{
			if (_activeAmazonEdit is not { } session || sender is not Button button)
				return;

			var currentValue = session.Kind == AmazonColumnKind.DeliveryDate
				? session.Item.AmazonDeliveryDate
				: session.Item.AmazonReturnDate;

			var calendar = new CalendarView
			{
				SelectionMode = CalendarViewSelectionMode.Single,
			};

			if (currentValue is { } existingDate)
			{
				calendar.SelectedDates.Add(existingDate);
				calendar.SetDisplayDate(existingDate);
			}

			var flyout = new Flyout
			{
				Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
			};

			var suppressSelectionCommit = currentValue is not null;
			calendar.SelectedDatesChanged += (_, args) =>
			{
				if (suppressSelectionCommit)
				{
					suppressSelectionCommit = false;
					return;
				}

				if (args.AddedDates.Count == 0)
					return;

				var selected = new DateTimeOffset(args.AddedDates[0].Date, TimeSpan.Zero);
				session.EditorTextBox.Text = selected.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
				flyout.Hide();
				CommitActiveAmazonEdit();
			};

			var todayButton = new Button
			{
				Content = Strings.Today.GetLocalizedResource(),
			};
			todayButton.Click += (_, _) =>
			{
				var today = new DateTimeOffset(DateTimeOffset.Now.Date, TimeSpan.Zero);
				session.EditorTextBox.Text = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
				flyout.Hide();
				CommitActiveAmazonEdit();
			};

			var clearButton = new Button
			{
				Content = Strings.Clear.GetLocalizedResource(),
			};
			clearButton.Click += (_, _) =>
			{
				session.EditorTextBox.Text = string.Empty;
				flyout.Hide();
				CommitActiveAmazonEdit();
			};

			var actionsRow = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				HorizontalAlignment = HorizontalAlignment.Right,
				Spacing = 8,
			};
			actionsRow.Children.Add(todayButton);
			actionsRow.Children.Add(clearButton);

			var panel = new StackPanel
			{
				Spacing = 8,
			};
			panel.Children.Add(calendar);
			panel.Children.Add(actionsRow);

			flyout.Content = panel;
			flyout.Opening += (_, _) => _isAmazonCalendarFlyoutOpen = true;
			flyout.Closed += (_, _) =>
			{
				_isAmazonCalendarFlyoutOpen = false;
				if (ReferenceEquals(_activeAmazonEdit, session))
					session.EditorTextBox.Focus(FocusState.Programmatic);
			};

			flyout.ShowAt(button);
		}

		private async void SyncGoogleSheet_Click(object sender, RoutedEventArgs e)
		{
			var service = Ioc.Default.GetService<IAmazonAccountMetadataService>();
			if (service is null)
				return;

			var paths = ParentShellPageInstance?.ShellViewModel?.FilesAndFolders
				.Select(x => x.ItemPath)
				.Where(p => !string.IsNullOrEmpty(p))
				.Cast<string>()
				.ToArray();

			var (success, message) = await service.SyncWithGoogleSheetAsync(paths);
			if (!success)
				await DialogDisplayHelper.ShowDialogAsync(Strings.AmazonSheetSync.GetLocalizedResource(), message);
		}

		private async void PullGoogleSheet_Click(object sender, RoutedEventArgs e)
		{
			var service = Ioc.Default.GetService<IAmazonAccountMetadataService>();
			if (service is null)
				return;

			var paths = ParentShellPageInstance?.ShellViewModel?.FilesAndFolders
				.Select(x => x.ItemPath)
				.Where(p => !string.IsNullOrEmpty(p))
				.Cast<string>()
				.ToArray();

			var (success, message) = await service.PullFromGoogleSheetAsync(paths);
			if (!success)
				await DialogDisplayHelper.ShowDialogAsync(Strings.AmazonSheetSync.GetLocalizedResource(), message);
		}

		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void AmazonBadgeCell_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
		{
			if (sender is Grid cell && TryParseColumnKind(cell.Tag, out var kind))
				UpdateAmazonCellBadge(cell, kind, args.NewValue as ListedItem);
		}

		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void ResetContainerAmazonCells(SelectorItem container, ListedItem? item)
		{
			if (_activeAmazonEdit is { } session && ReferenceEquals(container.FindDescendant(GetCellGridName(session.Kind)), session.CellGrid))
				CancelActiveAmazonEdit();

			foreach (var kind in AllAmazonColumnKinds)
			{
				if (container.FindDescendant(GetCellGridName(kind)) is not Grid cell)
					continue;

				var (editorContainerName, _, displayName, editIconName, _, _, copyButtonName) = GetCellElementNames(kind);
				if (!string.IsNullOrEmpty(editorContainerName) && cell.FindDescendant(editorContainerName) is UIElement editor)
					editor.Visibility = Visibility.Collapsed;
				if (!string.IsNullOrEmpty(displayName) && cell.FindDescendant(displayName) is UIElement display)
					display.Visibility = Visibility.Visible;
				if (!string.IsNullOrEmpty(editIconName) && cell.FindDescendant(editIconName) is UIElement icon)
					icon.Visibility = Visibility.Collapsed;
				if (!string.IsNullOrEmpty(copyButtonName) && cell.FindDescendant(copyButtonName) is UIElement copyBtn)
					copyBtn.Visibility = Visibility.Collapsed;

				UpdateAmazonCellBadge(cell, kind, item);
			}
		}

		[DynamicWindowsRuntimeCast(typeof(SelectorItem))]
		[DynamicWindowsRuntimeCast(typeof(Grid))]
		private void RefreshVisibleAmazonBadges()
		{
			if (FileList.ItemsPanelRoot is not { } panel)
				return;

			foreach (var child in panel.Children)
			{
				if (child is SelectorItem container &&
					FileList.ItemFromContainer(container) is ListedItem item)
				{
					item.RefreshAmazonReturnHighlight();
					foreach (var kind in AllAmazonColumnKinds)
					{
						if (container.FindDescendant(GetCellGridName(kind)) is Grid cell)
							UpdateAmazonCellBadge(cell, kind, item);
					}
				}
			}
		}

		[DynamicWindowsRuntimeCast(typeof(Border))]
		[DynamicWindowsRuntimeCast(typeof(TextBlock))]
		private void UpdateAmazonCellBadge(Grid cell, AmazonColumnKind kind, ListedItem? item)
		{
			var (_, _, _, _, badgeName, textBlockName, _) = GetCellElementNames(kind);
			if (string.IsNullOrEmpty(badgeName) ||
				cell.FindDescendant(badgeName) is not Border badge ||
				cell.FindDescendant(textBlockName) is not TextBlock textBlock)
			{
				return;
			}

			var (tone, weight) = GetBadgeStyle(kind, item);
			ApplyBadgeStyle(badge, textBlock, tone, weight);
		}

		private static (AmazonBadgeTone Tone, FontWeight Weight) GetBadgeStyle(AmazonColumnKind kind, ListedItem? item)
		{
			if (item is null)
				return (AmazonBadgeTone.None, FontWeights.Normal);

			return kind switch
			{
				AmazonColumnKind.DeliveryDate => item.HasAmazonDeliveryDate
					? (AmazonBadgeTone.Green, FontWeights.SemiBold)
					: (AmazonBadgeTone.None, FontWeights.Normal),

				AmazonColumnKind.ReturnDate => item.AmazonReturnUrgency switch
				{
					AmazonReturnUrgency.Overdue => (AmazonBadgeTone.Red, FontWeights.SemiBold),
					AmazonReturnUrgency.Upcoming => (AmazonBadgeTone.Amber, FontWeights.SemiBold),
					_ => (AmazonBadgeTone.None, FontWeights.Normal),
				},

				AmazonColumnKind.ExpectedRrDate => !item.HasAmazonExpectedRrDate
					? (AmazonBadgeTone.None, FontWeights.Normal)
					: item.AmazonExpectedRrUrgency switch
					{
						AmazonReturnUrgency.Overdue => (AmazonBadgeTone.Red, FontWeights.SemiBold),
						AmazonReturnUrgency.Upcoming => (AmazonBadgeTone.Amber, FontWeights.SemiBold),
						_ => (AmazonBadgeTone.Blue, FontWeights.SemiBold),
					},

				AmazonColumnKind.AccountBalance => item.HasAmazonAccountBalance
					? (AmazonBadgeTone.Amber, FontWeights.Bold)
					: (AmazonBadgeTone.None, FontWeights.Normal),

				AmazonColumnKind.AccountStatus => item.AmazonAccountStatus switch
				{
					"Closed" => (AmazonBadgeTone.Red, FontWeights.SemiBold),
					"Digital Purchase Active" => (AmazonBadgeTone.Blue, FontWeights.SemiBold),
					"Active" => (AmazonBadgeTone.Green, FontWeights.SemiBold),
					_ => (AmazonBadgeTone.None, FontWeights.Normal),
				},

				AmazonColumnKind.Country => item.HasAmazonCountry
					? (AmazonBadgeTone.Neutral, FontWeights.SemiBold)
					: (AmazonBadgeTone.None, FontWeights.Normal),

				_ => (AmazonBadgeTone.None, FontWeights.Normal),
			};
		}

		private static void ApplyBadgeStyle(Border badge, TextBlock textBlock, AmazonBadgeTone tone, FontWeight weight)
		{
			if (tone == AmazonBadgeTone.None)
			{
				badge.Padding = new Thickness(0);
				badge.Background = null;
				textBlock.ClearValue(TextBlock.ForegroundProperty);
				textBlock.ClearValue(OpacityProperty);
				textBlock.ClearValue(TextBlock.FontWeightProperty);
				return;
			}

			var (bgKey, fgKey) = tone switch
			{
				AmazonBadgeTone.Green => ("SystemFillColorSuccessBackgroundBrush", "SystemFillColorSuccessBrush"),
				AmazonBadgeTone.Red => ("SystemFillColorCriticalBackgroundBrush", "SystemFillColorCriticalBrush"),
				AmazonBadgeTone.Amber => ("SystemFillColorCautionBackgroundBrush", "SystemFillColorCautionBrush"),
				AmazonBadgeTone.Blue => ("SystemFillColorAttentionBackgroundBrush", "SystemFillColorAttentionBrush"),
				_ => ("ControlFillColorSecondaryBrush", "TextFillColorPrimaryBrush"),
			};

			badge.Padding = new Thickness(6, 2, 6, 2);
			badge.Background = GetThemeBrush(bgKey) ?? GetThemeBrush("ControlFillColorSecondaryBrush");
			if (GetThemeBrush(fgKey) is { } fg)
				textBlock.Foreground = fg;
			else
				textBlock.ClearValue(TextBlock.ForegroundProperty);

			textBlock.Opacity = 1d;
			textBlock.FontWeight = weight;
		}

		[DynamicWindowsRuntimeCast(typeof(Brush))]
		private static Brush? GetThemeBrush(string resourceKey)
		{
			return Application.Current.Resources.TryGetValue(resourceKey, out var value) ? value as Brush : null;
		}

		private static bool IsDescendantOf(DependencyObject element, DependencyObject ancestor)
		{
			for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
			{
				if (ReferenceEquals(current, ancestor))
					return true;
			}

			return false;
		}

		private static bool TryParseAmazonDate(string input, out DateTimeOffset result)
		{
			if (DateTimeOffset.TryParseExact(input, DateParseFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out result) ||
				DateTimeOffset.TryParse(input, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out result) ||
				DateTimeOffset.TryParse(input, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out result))
			{
				result = new DateTimeOffset(result.Date, TimeSpan.Zero);
				return true;
			}

			result = default;
			return false;
		}

		private static bool TryParseAmazonBalance(string input, out decimal result)
		{
			return decimal.TryParse(input, NumberStyles.Number, CultureInfo.CurrentCulture, out result) ||
				decimal.TryParse(input, NumberStyles.Number, CultureInfo.InvariantCulture, out result);
		}
	}
}
