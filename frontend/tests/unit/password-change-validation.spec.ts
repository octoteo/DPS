import { describe, expect, it } from 'vitest'
import { validatePasswordChange } from '@/modules/auth/password-change-validation'

describe('first password change validation', () => {
  it('requires current, new and confirmation values', () => {
    expect(validatePasswordChange({ currentPassword: '', newPassword: '', confirmation: '' })).toEqual({
      currentPassword: ['请输入当前密码。'],
      newPassword: ['请输入新密码。'],
      confirmation: ['请再次输入新密码。'],
    })
  })

  it('rejects a mismatched confirmation and reuse of the current password', () => {
    expect(
      validatePasswordChange({
        currentPassword: 'Same-Password-1!',
        newPassword: 'Same-Password-1!',
        confirmation: 'Different-Password-2!',
      }),
    ).toEqual({
      confirmation: ['两次输入的新密码不一致。'],
      newPassword: ['新密码不能与当前密码相同。'],
    })
  })

  it('accepts distinct matching values without duplicating Server password policy', () => {
    expect(
      validatePasswordChange({
        currentPassword: 'Temporary-1!',
        newPassword: 'Personal-2!',
        confirmation: 'Personal-2!',
      }),
    ).toEqual({})
  })
})
