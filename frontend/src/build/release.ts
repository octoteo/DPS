export const hmiReleaseId = __HMI_RELEASE_ID__
export const contractVersion = __CONTRACT_VERSION__
export const apiContractVersion = __API_CONTRACT_VERSION__
export const realtimeContractVersion = __REALTIME_CONTRACT_VERSION__

/**
 * 格式化操作员展示版本号：统一呈现工业大写前缀（如 V2.7.0），去除面向操作员无意义的技术内部后缀
 */
export function formatDisplayVersion(releaseId: string = hmiReleaseId): string {
  if (!releaseId) return 'V2.7.0'
  const clean = releaseId
    .trim()
    .replace(/^[vV]/, '')
    .replace(/-(?:dev|engineering-build|rc\d*|candidate\d*)$/i, '')
  return clean ? `V${clean}` : 'V2.7.0'
}

export const displayReleaseVersion = formatDisplayVersion(hmiReleaseId)

