import { inject } from 'vue'
import { appServicesKey } from './service-key'

export function useServices() {
  const services = inject(appServicesKey)
  if (!services) throw new Error('App services are not available.')
  return services
}
