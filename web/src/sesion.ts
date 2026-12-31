// Quién ha entrado. Vive fuera de React porque también la cierra el cliente de la API, cuando el servidor dice que ha caducado.
import { createContext, useContext, useSyncExternalStore } from 'react';
import type { SesionVisible } from './api.gen';

interface Estado {
  yo: SesionVisible | null;
  pantalla: 'acceso' | 'codigo';
  mensaje: string;
}

let estado: Estado = { yo: null, pantalla: 'acceso', mensaje: '' };
const oyentes = new Set<() => void>();
const cambiar = (nuevo: Estado) => {
  estado = nuevo;
  oyentes.forEach(o => o());
};

export const leerSesion = () => estado;
export const abrirSesion = (yo: SesionVisible) => cambiar({ yo, pantalla: 'acceso', mensaje: '' });
export const pedirAcceso = (mensaje = '') => cambiar({ yo: null, pantalla: 'acceso', mensaje });
export const pedirCodigo = () => cambiar({ yo: null, pantalla: 'codigo', mensaje: '' });
export const useSesion = () =>
  useSyncExternalStore(oyente => {
    oyentes.add(oyente);
    return () => {
      oyentes.delete(oyente);
    };
  }, leerSesion);

const Yo = createContext<SesionVisible | null>(null);
export const ConYo = Yo.Provider;
/** Solo dentro del panel, donde siempre hay alguien. */
export const useYo = () => useContext(Yo)!;
