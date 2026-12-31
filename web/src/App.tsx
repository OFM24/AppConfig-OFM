import { QueryClientProvider } from '@tanstack/react-query';
import { createHashRouter } from 'react-router';
import { RouterProvider } from 'react-router/dom';
import { consultas } from './api';
import { Auditoria } from './auditoria';
import { Cuenta } from './cuenta';
import { Raiz } from './marco';
import { Proyecto } from './proyecto';
import { Proyectos } from './proyectos';
import { Usuarios } from './usuarios';

/**
 * El enrutador numera las páginas que abre para poder frenar «atrás», pero no las direcciones escritas a mano: a esas se les pone aquí el número
 * que les toca, antes de que las vea. Sin él, salir de ellas perdería los cambios sin publicar aunque se cancelase.
 */
function numerarDirecciones() {
  const numero = () => (history.state as { idx?: number } | null)?.idx;
  let indice = numero() ?? 0;
  const anotar = () => {
    indice = numero() ?? indice;
  };
  addEventListener(
    'popstate',
    () => {
      if (numero() === undefined)
        history.replaceState({ usr: null, key: crypto.getRandomValues(new Uint32Array(1))[0]!.toString(36), idx: indice + 1 }, '');
      anotar();
    },
    true
  );
  return anotar;
}

// Direcciones con #: las usan el SSO al volver y los enlaces que la gente ya tiene guardados.
export function crearRutas(conSso: boolean) {
  const alNavegar = numerarDirecciones();
  const rutas = createHashRouter([
    {
      element: <Raiz conSso={conSso} />,
      children: [
        { path: '/proyectos/:clave/:entorno?/:vista?', element: <Proyecto /> },
        { path: '/usuarios', element: <Usuarios /> },
        { path: '/auditoria', element: <Auditoria /> },
        { path: '/cuenta', element: <Cuenta conSso={conSso} /> },
        { path: '*', element: <Proyectos /> }
      ]
    }
  ]);
  rutas.subscribe(alNavegar);
  return rutas;
}

export const App = ({ rutas }: { rutas: ReturnType<typeof crearRutas> }) => (
  <QueryClientProvider client={consultas}>
    <RouterProvider router={rutas} />
  </QueryClientProvider>
);
