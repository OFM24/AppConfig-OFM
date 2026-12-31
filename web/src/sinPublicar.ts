// Los cambios de la tabla de valores que aún no se han publicado: se perderían al salir de la página.
import { useEffect } from 'react';
import { useBlocker } from 'react-router';

let hay = false;

/** Pregunta solo si hay algo que perder. */
export const puedeSalir = () => !hay || confirm('Hay cambios sin publicar. ¿Salir y descartarlos?');
export const descartarSinPublicar = () => {
  hay = false;
};

export function useAvisoAlSalir(pendientes: boolean) {
  useEffect(() => {
    hay = pendientes;
    return descartarSinPublicar;
  }, [pendientes]);
  const bloqueo = useBlocker(({ currentLocation, nextLocation }) => currentLocation.pathname !== nextLocation.pathname && !puedeSalir());
  useEffect(() => {
    if (bloqueo.state === 'blocked') bloqueo.reset();
  }, [bloqueo]);
  useEffect(() => {
    const alCerrar = (evento: BeforeUnloadEvent) => {
      if (hay) evento.preventDefault();
    };
    addEventListener('beforeunload', alCerrar);
    return () => removeEventListener('beforeunload', alCerrar);
  }, []);
}
