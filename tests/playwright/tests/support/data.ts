export const SubCategory = {
  Hardware: 1,
  SoftwareInstallation: 2,
  Network: 3,
  Outage: 4,
  AccountAccess: 5,
  PasswordReset: 6,
  Vpn: 7,
  Email: 8,
  Printer: 9,
} as const;

export function validHardwareRequest(title = 'Laptop will not boot') {
  return {
    title,
    description: 'It shows a black screen after the update.',
    subCategoryId: SubCategory.Hardware,
    assetTag: 'LT-0042',
    deviceType: 'Laptop',
  };
}