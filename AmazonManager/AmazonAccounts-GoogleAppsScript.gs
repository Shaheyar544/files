/**
 * Files - Amazon Account Manager <-> Google Sheets Sync Script
 *
 * SETUP INSTRUCTIONS:
 * 1. Open your Google Sheet -> Extensions -> Apps Script.
 * 2. Delete any code in Code.gs and paste this entire file.
 * 3. (Optional) Set SYNC_SECRET below to any password string, and enter the same secret in Files Settings.
 * 4. Run `setupSheetOnce` once from the Apps Script toolbar (optional, auto-runs on first sync too).
 * 5. Click Deploy -> New deployment -> Type: Web app
 *    - Execute as: Me
 *    - Who has access: Anyone
 * 6. Copy the Web app URL (https://script.google.com/macros/s/.../exec)
 *    and paste it into Files -> Settings -> Layout -> Google Sheets sync.
 */

const SHEET_NAME = 'AmazonAccounts';
const SYNC_SECRET = ''; // Optional: set a secret string and match it in Files Settings

const HEADERS = [
  'Folder Name',
  'Country',
  'Account Status',
  'Delivery Date',
  'Return Date',
  'Expected RR Date',
  'Days Left',
  'Account Balance',
  'Email',
  'Password',
  'Master Recovery Email',
  'Updated At (UTC)',
  'Folder Path',
];

const COUNTRY_OPTIONS = ['UK', 'UAE', 'SA', 'IT', 'US', 'DE', 'FR', 'ES', 'CA', 'JP', 'IN', 'AU'];
const STATUS_OPTIONS = ['Digital Purchase Active', 'Active', 'Closed'];

function setupSheetOnce() {
  const sheet = getOrCreateSheet_();
  ensureStructure_(sheet);
}

function doGet(e) {
  try {
    const secret = (e && e.parameter && e.parameter.secret) ? String(e.parameter.secret) : '';
    if (!isAuthorized_(secret)) {
      return jsonOutput_({ ok: false, error: 'Unauthorized: invalid secret token.' });
    }

    const sheet = getOrCreateSheet_();
    ensureStructure_(sheet);

    const lastRow = sheet.getLastRow();
    if (lastRow < 2) {
      return jsonOutput_({ ok: true, updated: 0, rows: [] });
    }

    const values = sheet.getRange(2, 1, lastRow - 1, HEADERS.length).getValues();
    const rows = [];

    for (let i = 0; i < values.length; i++) {
      const r = values[i];
      const folderName = asText_(r[0]);
      if (!folderName) continue;

      rows.push({
        FolderName: folderName,
        Country: asText_(r[1]) || null,
        AccountStatus: asText_(r[2]) || null,
        DeliveryDate: formatDateCell_(r[3]),
        ReturnDate: formatDateCell_(r[4]),
        ExpectedRrDate: formatDateCell_(r[5]),
        DaysLeft: typeof r[6] === 'number' ? Math.round(r[6]) : null,
        AccountBalance: r[7] === '' || r[7] === null ? null : String(r[7]),
        Email: asText_(r[8]) || null,
        Password: asText_(r[9]) || null,
        MasterRecoveryEmail: asText_(r[10]) || null,
        UpdatedAtUtc: asText_(r[11]) || null,
        FolderPath: asText_(r[12]) || '',
      });
    }

    return jsonOutput_({ ok: true, updated: rows.length, rows: rows });
  } catch (err) {
    return jsonOutput_({ ok: false, error: String(err) });
  }
}

function doPost(e) {
  try {
    const raw = (e && e.postData && e.postData.contents) ? e.postData.contents : '{}';
    const payload = JSON.parse(raw);

    if (!isAuthorized_(payload.Secret || '')) {
      return jsonOutput_({ ok: false, error: 'Unauthorized: invalid secret token.' });
    }

    const sheet = getOrCreateSheet_();
    ensureStructure_(sheet);

    const incomingRows = Array.isArray(payload.Rows) ? payload.Rows : [];
    if (incomingRows.length === 0) {
      return jsonOutput_({ ok: true, updated: 0, rows: [] });
    }

    const lastRow = sheet.getLastRow();
    const rowByFolderName = {};
    if (lastRow >= 2) {
      const existingNames = sheet.getRange(2, 1, lastRow - 1, 1).getValues();
      for (let i = 0; i < existingNames.length; i++) {
        const name = asText_(existingNames[i][0]).toLowerCase();
        if (name) rowByFolderName[name] = i + 2;
      }
    }

    let updatedCount = 0;
    for (let i = 0; i < incomingRows.length; i++) {
      const dto = incomingRows[i];
      const folderName = asText_(dto.FolderName);
      if (!folderName) continue;

      const key = folderName.toLowerCase();
      let targetRow = rowByFolderName[key];
      if (!targetRow) {
        targetRow = sheet.getLastRow() + 1;
        rowByFolderName[key] = targetRow;
      }

      const balanceValue = (dto.AccountBalance !== null && dto.AccountBalance !== undefined && dto.AccountBalance !== '')
        ? Number(dto.AccountBalance)
        : '';

      const rowValues = [
        folderName,
        asText_(dto.Country),
        asText_(dto.AccountStatus),
        asText_(dto.DeliveryDate),
        asText_(dto.ReturnDate),
        `=IF(E${targetRow}="","",E${targetRow}+30)`,
        `=IF(F${targetRow}="","",F${targetRow}-TODAY())`,
        isNaN(balanceValue) ? '' : balanceValue,
        asText_(dto.Email),
        asText_(dto.Password),
        asText_(dto.MasterRecoveryEmail),
        asText_(dto.UpdatedAtUtc) || new Date().toISOString(),
        asText_(dto.FolderPath),
      ];

      sheet.getRange(targetRow, 1, 1, HEADERS.length).setValues([rowValues]);
      applyRowValidationsAndFormats_(sheet, targetRow);
      updatedCount++;
    }

    return jsonOutput_({ ok: true, updated: updatedCount });
  } catch (err) {
    return jsonOutput_({ ok: false, error: String(err) });
  }
}

function getOrCreateSheet_() {
  const ss = SpreadsheetApp.getActiveSpreadsheet();
  let sheet = ss.getSheetByName(SHEET_NAME);
  if (!sheet) {
    sheet = ss.insertSheet(SHEET_NAME);
  }
  return sheet;
}

function ensureStructure_(sheet) {
  const currentHeaders = sheet.getRange(1, 1, 1, HEADERS.length).getValues()[0];
  let needsHeader = false;
  for (let i = 0; i < HEADERS.length; i++) {
    if (currentHeaders[i] !== HEADERS[i]) {
      needsHeader = true;
      break;
    }
  }

  if (needsHeader) {
    sheet.getRange(1, 1, 1, HEADERS.length).setValues([HEADERS]);
    const headerRange = sheet.getRange(1, 1, 1, HEADERS.length);
    headerRange.setFontWeight('bold');
    headerRange.setBackground('#1F2937');
    headerRange.setFontColor('#FFFFFF');
    sheet.setFrozenRows(1);

    // Apply dropdown validations for rows 2..500
    applyRangeValidations_(sheet, 2, 500);
    applyConditionalFormats_(sheet);
  }
}

function applyRowValidationsAndFormats_(sheet, rowIndex) {
  applyRangeValidations_(sheet, rowIndex, 1);
}

function applyRangeValidations_(sheet, startRow, numRows) {
  const countryRule = SpreadsheetApp.newDataValidation()
    .requireValueInList(COUNTRY_OPTIONS, true)
    .setAllowInvalid(true)
    .build();
  sheet.getRange(startRow, 2, numRows, 1).setDataValidation(countryRule);

  const statusRule = SpreadsheetApp.newDataValidation()
    .requireValueInList(STATUS_OPTIONS, true)
    .setAllowInvalid(true)
    .build();
  sheet.getRange(startRow, 3, numRows, 1).setDataValidation(statusRule);

  sheet.getRange(startRow, 4, numRows, 3).setNumberFormat('yyyy-mm-dd');
  sheet.getRange(startRow, 7, numRows, 1).setNumberFormat('0');
  sheet.getRange(startRow, 8, numRows, 1).setNumberFormat('#,##0.00').setFontWeight('bold');
}

function applyConditionalFormats_(sheet) {
  const rules = [];
  const deliveryRange = sheet.getRange('D2:D500');
  const returnRange = sheet.getRange('E2:E500');
  const balanceRange = sheet.getRange('H2:H500');
  const statusRange = sheet.getRange('C2:C500');

  rules.push(SpreadsheetApp.newConditionalFormatRule()
    .whenCellNotEmpty()
    .setBackground('#DCFCE7')
    .setFontColor('#166534')
    .setBold(true)
    .setRanges([deliveryRange])
    .build());

  rules.push(SpreadsheetApp.newConditionalFormatRule()
    .whenCellNotEmpty()
    .setBackground('#FEE2E2')
    .setFontColor('#991B1B')
    .setBold(true)
    .setRanges([returnRange])
    .build());

  rules.push(SpreadsheetApp.newConditionalFormatRule()
    .whenCellNotEmpty()
    .setBackground('#FEF3C7')
    .setFontColor('#92400E')
    .setBold(true)
    .setRanges([balanceRange])
    .build());

  rules.push(SpreadsheetApp.newConditionalFormatRule()
    .whenTextEqualTo('Closed')
    .setBackground('#FEE2E2')
    .setFontColor('#991B1B')
    .setBold(true)
    .setRanges([statusRange])
    .build());

  rules.push(SpreadsheetApp.newConditionalFormatRule()
    .whenTextEqualTo('Digital Purchase Active')
    .setBackground('#DBEAFE')
    .setFontColor('#1E40AF')
    .setBold(true)
    .setRanges([statusRange])
    .build());

  rules.push(SpreadsheetApp.newConditionalFormatRule()
    .whenTextEqualTo('Active')
    .setBackground('#DCFCE7')
    .setFontColor('#166534')
    .setBold(true)
    .setRanges([statusRange])
    .build());

  sheet.setConditionalFormatRules(rules);
}

function isAuthorized_(secret) {
  if (!SYNC_SECRET) return true;
  return String(secret || '') === SYNC_SECRET;
}

function asText_(value) {
  return value === null || value === undefined ? '' : String(value).trim();
}

function formatDateCell_(value) {
  if (value === null || value === undefined || value === '') return null;
  if (Object.prototype.toString.call(value) === '[object Date]' && !isNaN(value.getTime())) {
    return Utilities.formatDate(value, Session.getScriptTimeZone(), 'yyyy-MM-dd');
  }
  const text = String(value).trim();
  return text || null;
}

function jsonOutput_(obj) {
  return ContentService
    .createTextOutput(JSON.stringify(obj))
    .setMimeType(ContentService.MimeType.JSON);
}
