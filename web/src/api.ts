import { avisar, crearApi, mensajeDe } from '@ofm24/ui';
import { QueryClient, useSuspenseQuery } from '@tanstack/react-query';
import { leerSesion, pedirAcceso } from './sesion';

export const api = crearApi({
  cabeceras: () => ({ 'X-Requested-With': 'panel' }),
  alCaducar: () => {
    if (leerSesion().yo) pedirAcceso('La sesión ha caducado.');
  },
  mensajes: { 429: 'Demasiados intentos. Espera un minuto.' }
});

/** Ruta con cada parte escapada. */
export const ruta = (...partes: string[]) => '/' + partes.map(encodeURIComponent).join('/');

// «always»: sin internet también se intenta, porque el servidor puede estar en este equipo o en la red local.
// Nada se recarga solo ni se guarda entre páginas: quien edita debe saber sobre qué versión lo hace.
export const consultas = new QueryClient({
  defaultOptions: { queries: { networkMode: 'always', retry: false, gcTime: 0, refetchOnWindowFocus: false, refetchOnReconnect: false } }
});

/** Lee de la API. La clave es la propia dirección. */
export const useLeer = <T>(direccion: string) => useSuspenseQuery({ queryKey: [direccion], queryFn: () => api<T>('GET', direccion) }).data;

/** Vuelve a leer lo que se está viendo, avisos incluidos. No falla: la acción ya está hecha, así que solo se avisa de que falta verla. */
export const refrescar = () =>
  consultas.invalidateQueries({}, { throwOnError: true }).catch((error: unknown) => {
    if (leerSesion().yo) avisar(`Hecho, pero no se ha podido recargar la página. ${mensajeDe(error)}`, true);
  });
