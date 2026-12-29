// Los cambios que se preparan en la tabla antes de publicarlos. Sin React: solo las reglas.
import type { EntradaVisible } from './api.gen';
import type { Tipo } from './comunes';

export interface CambioPendiente { clave: string; tipo: Tipo; valor?: string; quitar?: true; excluir?: true }
/** Por clave en minúsculas: el servidor no distingue mayúsculas. */
export type Pendientes = ReadonlyMap<string, CambioPendiente>;
export interface Fila { entrada?: EntradaVisible; cambio?: CambioPendiente }

export const id = (clave: string) => clave.toLowerCase();

export function sinCambio(pendientes: Pendientes, clave: string): Pendientes {
  const nuevos = new Map(pendientes);
  nuevos.delete(id(clave));
  return nuevos;
}

/** Deshacer un cambio a mano equivale a no tenerlo. */
export function apuntar(pendientes: Pendientes, entradas: readonly EntradaVisible[], cambio: CambioPendiente): Pendientes {
  const original = entradas.find(e => id(e.clave) === id(cambio.clave)), propia = !!original && !original.heredada;
  const igual = cambio.quitar ? !propia : cambio.excluir ? original?.tipo === 'Excluida'
    : propia && original.clave === cambio.clave && original.tipo === cambio.tipo && cambio.tipo !== 'Secreto' && original.valor === cambio.valor;
  return igual ? sinCambio(pendientes, cambio.clave) : new Map(pendientes).set(id(cambio.clave), cambio);
}

export function filas(entradas: readonly EntradaVisible[], pendientes: Pendientes, buscado: string): Fila[] {
  const todas = new Map<string, Fila>(entradas.map(e => [id(e.clave), { entrada: e }]));
  for (const [k, cambio] of pendientes) todas.set(k, { ...todas.get(k), cambio });
  const filtro = id(buscado.trim());
  return [...todas].filter(([k]) => k.includes(filtro)).sort(([a], [b]) => a < b ? -1 : 1).map(([, f]) => f);
}

/** Comprueba la clave y el valor escritos. Devuelve el valor tal como se publica. */
export function comprobarClave(clave: string) {
  if (!/^[A-Za-z0-9_]+([.:-][A-Za-z0-9_]+)*$/.test(clave)) throw new Error('La clave solo admite letras sin acentos, números y . _ : - entre medias.');
}

export function comprobarValor(tipo: Tipo, escrito: string) {
  if (tipo !== 'Numero' && tipo !== 'Json') return escrito;
  const valor = escrito.trim();
  let leido: unknown;
  try { leido = JSON.parse(valor); } catch { throw new Error(tipo === 'Json' ? 'El JSON no es válido.' : 'No es un número válido.'); }
  if (tipo === 'Numero' && typeof leido !== 'number') throw new Error('No es un número válido.');
  if (tipo === 'Json' && (leido === null || typeof leido !== 'object')) throw new Error('Debe ser un objeto o una lista.');
  return valor;
}
