// Los cambios que se preparan en la tabla antes de publicarlos. Sin React: solo las reglas.
import type { EntradaVisible } from './api.gen';
import type { Tipo } from './comunes';

export interface CambioPendiente {
  clave: string;
  tipo: Tipo;
  valor?: string;
  quitar?: true;
  excluir?: true;
}
/** Por clave en minúsculas: el servidor no distingue mayúsculas. */
export type Pendientes = ReadonlyMap<string, CambioPendiente>;
export interface Fila {
  entrada?: EntradaVisible;
  cambio?: CambioPendiente;
}

export const id = (clave: string) => clave.toLowerCase();

export function sinCambio(pendientes: Pendientes, clave: string): Pendientes {
  const nuevos = new Map(pendientes);
  nuevos.delete(id(clave));
  return nuevos;
}

/** Deshacer un cambio a mano equivale a no tenerlo. */
export function apuntar(pendientes: Pendientes, entradas: readonly EntradaVisible[], cambio: CambioPendiente): Pendientes {
  const original = entradas.find(e => id(e.clave) === id(cambio.clave));
  return dejaIgual(original, cambio) ? sinCambio(pendientes, cambio.clave) : new Map(pendientes).set(id(cambio.clave), cambio);
}

function dejaIgual(original: EntradaVisible | undefined, cambio: CambioPendiente) {
  const propia = !!original && !original.heredada;
  if (cambio.quitar) return !propia;
  if (cambio.excluir) return original?.tipo === 'Excluida';
  // De un secreto no se sabe si es el mismo.
  if (!propia || cambio.tipo === 'Secreto') return false;
  return original.clave === cambio.clave && original.tipo === cambio.tipo && original.valor === cambio.valor;
}

export function filas(entradas: readonly EntradaVisible[], pendientes: Pendientes, buscado: string): Fila[] {
  const todas = new Map<string, Fila>(entradas.map(e => [id(e.clave), { entrada: e }]));
  for (const [k, cambio] of pendientes) todas.set(k, { ...todas.get(k), cambio });
  const filtro = id(buscado.trim());
  return [...todas]
    .filter(([k]) => k.includes(filtro))
    .sort(([a], [b]) => (a < b ? -1 : 1))
    .map(([, f]) => f);
}

export type Accion = 'deshacer' | 'ver' | 'editar' | 'sobrescribir' | 'quitar' | 'heredar' | 'volver-a-heredar' | 'excluir';

/** Cómo se enseña una fila: lo que vale, de dónde sale y lo que se puede hacer con ella. */
export interface EstadoFila {
  clave: string;
  tipo: Tipo;
  valor: string;
  origen: string;
  pendiente: boolean;
  /** La aplicación dejará de recibir este valor, o ya no lo recibe. */
  quitada: boolean;
  heredada: boolean;
  acciones: Accion[];
}

export function estadoFila({ entrada, cambio }: Fila, esBase: boolean): EstadoFila {
  const seVa = !!(cambio?.quitar || cambio?.excluir);
  const visible = (cambio && !seVa ? cambio : entrada)!;
  return {
    clave: visible.clave,
    tipo: visible.tipo as Tipo,
    valor: visible.valor ?? '',
    origen: origenDe(entrada, cambio, esBase),
    pendiente: !!cambio,
    quitada: seVa || (!cambio && entrada?.tipo === 'Excluida'),
    heredada: !cambio && !!entrada?.heredada,
    acciones: accionesDe(entrada, cambio, esBase)
  };
}

function origenDe(entrada: EntradaVisible | undefined, cambio: CambioPendiente | undefined, esBase: boolean) {
  if (cambio?.excluir) return 'Se excluirá';
  if (cambio?.quitar) return entrada?.tipo === 'Excluida' || entrada?.sobrescribe ? 'Volverá a heredar' : 'Se quitará';
  if (cambio) return 'Sin publicar';
  if (entrada?.tipo === 'Excluida') return 'Excluida';
  if (entrada?.heredada) return 'Heredado de base';
  return entrada?.sobrescribe && !esBase ? 'Sobrescribe base' : 'Propio';
}

function accionesDe(entrada: EntradaVisible | undefined, cambio: CambioPendiente | undefined, esBase: boolean): Accion[] {
  if (cambio) return cambio.quitar || cambio.excluir ? ['deshacer'] : ['deshacer', 'editar'];
  if (entrada?.tipo === 'Excluida') return ['volver-a-heredar'];
  if (entrada?.heredada) return esBase ? ['sobrescribir'] : ['sobrescribir', 'excluir'];
  const quitar: Accion = entrada?.sobrescribe ? 'heredar' : 'quitar';
  return entrada?.tipo === 'Secreto' ? ['ver', 'editar', quitar] : ['editar', quitar];
}

/** Comprueba la clave y el valor escritos. Devuelve el valor tal como se publica. */
export function comprobarClave(clave: string) {
  if (!/^[A-Za-z0-9_]+([.:-][A-Za-z0-9_]+)*$/.test(clave))
    throw new Error('La clave solo admite letras sin acentos, números y . _ : - entre medias.');
}

export function comprobarValor(tipo: Tipo, escrito: string) {
  if (tipo !== 'Numero' && tipo !== 'Json') return escrito;
  const valor = escrito.trim();
  let leido: unknown;
  try {
    leido = JSON.parse(valor);
  } catch {
    throw new Error(tipo === 'Json' ? 'El JSON no es válido.' : 'No es un número válido.');
  }
  if (tipo === 'Numero' && typeof leido !== 'number') throw new Error('No es un número válido.');
  if (tipo === 'Json' && (leido === null || typeof leido !== 'object')) throw new Error('Debe ser un objeto o una lista.');
  return valor;
}
