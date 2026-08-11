export interface PasswordChangeFields {
  currentPassword: string
  newPassword: string
  confirmation: string
}

export function validatePasswordChange(fields: PasswordChangeFields): Record<string, string[]> {
  const errors: Record<string, string[]> = {}
  if (!fields.currentPassword) errors.currentPassword = ['请输入当前密码。']
  if (!fields.newPassword) errors.newPassword = ['请输入新密码。']
  if (!fields.confirmation) errors.confirmation = ['请再次输入新密码。']
  if (fields.newPassword && fields.confirmation && fields.newPassword !== fields.confirmation) {
    errors.confirmation = ['两次输入的新密码不一致。']
  }
  if (fields.currentPassword && fields.newPassword && fields.currentPassword === fields.newPassword) {
    errors.newPassword = ['新密码不能与当前密码相同。']
  }
  return errors
}
