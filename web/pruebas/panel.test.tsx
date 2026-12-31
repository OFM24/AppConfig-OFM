import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, expect, test, vi } from 'vitest';
import type { ConfiguracionVisible, EntradaVisible } from '../src/api.gen';
import { App, crearRutas } from '../src/App';
import { consultas } from '../src/api';
import { abrirSesion, pedirAcceso } from '../src/sesion';

const yo = { nombre: 'ana', esAdmin: true, segundoFactor: true, sso: false, conPassword: true };
const entrada = (clave: string, mas: Partial<EntradaVisible> = {}): EntradaVisible => ({
  clave,
  tipo: 'Texto',
  valor: 'a',
  heredada: false,
  sobrescribe: false,
  valorBase: null,
  tipoBase: null,
  ...mas
});
type Contestar = (cuerpo: any) => [estado: number, cuerpo?: unknown];
let servidor: Record<string, Contestar>, pedidas: { que: string; cuerpo: any }[], config: ConfiguracionVisible;
const ENTORNO = '/proyectos/tienda/entornos/dev',
  PAGINA = '#/proyectos/tienda/dev/valores';

beforeEach(() => {
  config = {
    proyecto: 'tienda',
    entorno: 'dev',
    version: 3,
    protegido: false,
    entradas: [entrada('Smtp:Host'), entrada('Nuevo', { tipo: 'Flag', valor: 'false' })]
  };
  pedidas = [];
  servidor = {
    'GET /avisos': () => [200, { keys: [], propuestas: [] }],
    'GET /proyectos': () => [
      200,
      [
        {
          clave: 'tienda',
          nombre: 'Tienda',
          entornos: [
            { nombre: 'base', esBase: true, nivel: 'Editor', protegido: false },
            { nombre: 'dev', esBase: false, nivel: 'Editor', protegido: false }
          ]
        }
      ]
    ],
    [`GET ${ENTORNO}/config`]: () => [200, config]
  };
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, { method, body }: RequestInit) => {
      const que = `${method} ${url.replace('/api', '')}`,
        leido = body ? JSON.parse(body as string) : undefined;
      pedidas.push({ que, cuerpo: leido });
      const [estado, respuesta] = servidor[que]?.(leido) ?? [404, { detail: 'No está: ' + que }];
      return new Response(respuesta === undefined ? null : JSON.stringify(respuesta), {
        status: estado,
        headers: { 'content-type': 'application/json' }
      });
    })
  );
  consultas.clear();
});

async function montar(hash: string, conSesion = true) {
  history.replaceState(null, '', hash);
  if (conSesion) abrirSesion(yo);
  else pedirAcceso();
  await act(async () => {
    render(<App rutas={crearRutas(true)} />);
  });
}
const cambiarHost = async (valor: string) => {
  await userEvent.click(within((await screen.findByText('Smtp:Host')).closest('tr')!).getByText('Editar'));
  const caja = screen.getByLabelText('Valor');
  await userEvent.clear(caja);
  await userEvent.type(caja, valor);
  await userEvent.click(screen.getByText('Aceptar'));
};

test('publica los cambios con la versión sobre la que se editó', async () => {
  servidor[`POST ${ENTORNO}/versiones`] = () => {
    config = { ...config, version: 4, entradas: [entrada('Smtp:Host', { valor: 'b' }), config.entradas[1]!] };
    return [200, { version: 4, propuesta: null }];
  };
  await montar(PAGINA);
  await cambiarHost('b');
  await userEvent.click(screen.getByRole('switch', { name: 'Nuevo' }));
  expect(screen.getByText('2 cambios')).toBeTruthy();
  await userEvent.click(screen.getByRole('switch', { name: 'Nuevo' })); // Volver a como estaba no es un cambio.
  expect(screen.getByText('1 cambio')).toBeTruthy();
  await userEvent.type(screen.getByLabelText('Comentario'), 'Otro servidor');
  await userEvent.click(screen.getByText('Publicar en dev'));
  expect(await screen.findByText('Publicada la versión 4.')).toBeTruthy();
  expect(pedidas.find(p => p.que.startsWith('POST'))!.cuerpo).toEqual({
    versionEsperada: 3,
    comentario: 'Otro servidor',
    cambios: [{ clave: 'Smtp:Host', tipo: 'Texto', valor: 'b' }]
  });
  await waitFor(() => expect(screen.queryByText('1 cambio')).toBeNull());
  expect(screen.getByText('Versión 4')).toBeTruthy();
});

test('si alguien publica antes, carga sus valores y conserva los cambios', async () => {
  let intentos = 0;
  servidor[`POST ${ENTORNO}/versiones`] = () => {
    if (intentos++ > 0) return [200, { version: 6, propuesta: null }];
    config = { ...config, version: 5, entradas: [...config.entradas, entrada('De:Otro')] };
    return [409, { detail: 'Conflicto' }];
  };
  await montar(PAGINA);
  await cambiarHost('b');
  await userEvent.click(screen.getByText('Publicar en dev'));
  expect(await screen.findByText(/Alguien ha publicado antes que tú/)).toBeTruthy();
  expect(screen.getByText('De:Otro')).toBeTruthy();
  expect(screen.getByText('1 cambio')).toBeTruthy();
  await userEvent.click(screen.getByText('Publicar en dev'));
  await screen.findByText('Publicada la versión 6.');
  expect(pedidas.filter(p => p.que.startsWith('POST')).map(p => p.cuerpo.versionEsperada)).toEqual([3, 5]);
});

test('si tampoco puede cargar lo del otro, lo dice en vez de darlo por cargado', async () => {
  await montar(PAGINA);
  await cambiarHost('b');
  servidor[`POST ${ENTORNO}/versiones`] = () => [409, { detail: 'Conflicto' }];
  servidor[`GET ${ENTORNO}/config`] = () => [500, { detail: 'La base de datos no responde.' }];
  await userEvent.click(screen.getByText('Publicar en dev'));
  expect(await screen.findByText('La base de datos no responde.')).toBeTruthy();
  expect(screen.getByText('1 cambio')).toBeTruthy();
});

test('si la recarga falla después de publicar, no repite la publicación y lo dice', async () => {
  servidor[`POST ${ENTORNO}/versiones`] = () => {
    servidor[`GET ${ENTORNO}/config`] = () => [500, { detail: 'La base de datos no responde.' }];
    return [200, { version: 4, propuesta: null }];
  };
  await montar(PAGINA);
  await cambiarHost('b');
  await userEvent.click(screen.getByText('Publicar en dev'));
  expect(await screen.findByText('Hecho, pero no se ha podido recargar la página. La base de datos no responde.')).toBeTruthy();
  expect(screen.queryByText('1 cambio')).toBeNull();
});

test('avisa al salir con cambios sin publicar', async () => {
  const confirmar = vi.fn(() => false);
  vi.stubGlobal('confirm', confirmar);
  await montar(PAGINA);
  await cambiarHost('b');
  await userEvent.click(screen.getByText('Proyectos'));
  expect(confirmar).toHaveBeenCalledExactlyOnceWith('Hay cambios sin publicar. ¿Salir y descartarlos?');
  expect(location.hash).toBe(PAGINA);
  expect(screen.getByText('1 cambio')).toBeTruthy();
  // Escribir otra dirección a mano.
  await act(async () => {
    location.hash = '#/usuarios';
    await new Promise(r => setTimeout(r, 50));
  });
  expect(confirmar).toHaveBeenCalledTimes(2);
  await waitFor(() => expect(location.hash).toBe(PAGINA));
  expect(screen.getByText('1 cambio')).toBeTruthy();
  const cierre = new Event('beforeunload', { cancelable: true });
  dispatchEvent(cierre);
  expect(cierre.defaultPrevented).toBe(true);
  confirmar.mockReturnValue(true);
  await userEvent.click(screen.getByText('Proyectos'));
  expect(await screen.findByText('Nuevo proyecto')).toBeTruthy();
  const libre = new Event('beforeunload', { cancelable: true });
  dispatchEvent(libre);
  expect(libre.defaultPrevented).toBe(false);
});

test('no se puede repetir una clave, y el tipo lo fija la base', async () => {
  config.entradas.push(entrada('Tiempo', { tipo: 'Numero', valor: '3', heredada: true }));
  await montar(PAGINA);
  await userEvent.click(await screen.findByText('Añadir clave'));
  await userEvent.type(screen.getByLabelText('Clave'), 'SMTP:HOST');
  await userEvent.click(screen.getByText('Aceptar'));
  expect(await screen.findByText('Esa clave ya existe.')).toBeTruthy();
  await userEvent.click(screen.getByText('Cancelar'));
  await userEvent.click(screen.getByText('Sobrescribir'));
  expect(screen.getByLabelText('Tipo')).toHaveProperty('disabled', true);
  expect(screen.getByLabelText('Valor')).toHaveProperty('value', '3');
});

test('entra con segundo factor y vuelve al acceso cuando la sesión caduca', async () => {
  servidor['POST /sesion'] = () => [200, { codigoPendiente: true }];
  servidor['POST /sesion/codigo'] = c => (c.valor === '123456' ? [200, yo] : [401, { detail: 'El código no es correcto.' }]);
  await montar('#/proyectos', false);
  await userEvent.type(screen.getByLabelText('Usuario'), 'ana');
  await userEvent.type(screen.getByLabelText('Contraseña'), 'x');
  await userEvent.click(screen.getByText('Entrar'));
  await userEvent.type(await screen.findByLabelText('Código'), '1{Enter}');
  expect(await screen.findByText('El código no es correcto.')).toBeTruthy();
  await userEvent.type(screen.getByLabelText('Código'), '{Backspace}123456{Enter}');
  servidor['GET /proyectos/tienda/entornos/base/config'] = () => [401];
  await userEvent.click(await screen.findByText('Tienda'));
  expect(await screen.findByText('La sesión ha caducado.')).toBeTruthy();
});

test('la vuelta del SSO explica qué ha pasado y limpia la dirección', async () => {
  await montar('#/acceso/sso-sin-cuenta', false);
  expect(await screen.findByText(/Tu usuario del SSO no puede entrar aquí/)).toBeTruthy();
  expect(location.hash).toBe('#/');
  expect(screen.getByText('Entrar con el SSO').getAttribute('href')).toBe('/api/sso/entrar');
});

test('la vuelta del SSO puede pedir el segundo factor', async () => {
  await montar('#/acceso/codigo', false);
  expect(await screen.findByText('Segundo factor')).toBeTruthy();
});

test('un fallo al cargar se cuenta en la página y no impide seguir', async () => {
  await montar('#/proyectos/otro');
  expect(await screen.findByText('El proyecto no existe o no tienes acceso.')).toBeTruthy();
  await userEvent.click(screen.getByText('Proyectos'));
  expect(await screen.findByText('Tienda')).toBeTruthy();
});
