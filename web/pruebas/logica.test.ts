import { expect, test } from 'vitest';
import type { EntradaVisible } from '../src/api.gen';
import { leerFlag, resumenFlag } from '../src/flags';
import { apuntar, comprobarClave, comprobarValor, filas, type Pendientes } from '../src/pendientes';

const entrada = (clave: string, mas: Partial<EntradaVisible> = {}): EntradaVisible => ({ clave, tipo: 'Texto', valor: 'a', heredada: false, sobrescribe: false, valorBase: null, tipoBase: null, ...mas });
const entradas = [entrada('Smtp:Host'), entrada('Token', { tipo: 'Secreto', valor: null }), entrada('Base', { heredada: true }), entrada('Fuera', { tipo: 'Excluida', valor: null })];
const nada: Pendientes = new Map();

test('deshacer un cambio a mano equivale a no tenerlo', () => {
  const uno = apuntar(nada, entradas, { clave: 'Smtp:Host', tipo: 'Texto', valor: 'b' });
  expect([...uno.keys()]).toEqual(['smtp:host']);
  expect(apuntar(uno, entradas, { clave: 'Smtp:Host', tipo: 'Texto', valor: 'a' }).size).toBe(0);
  expect(apuntar(nada, entradas, { clave: 'smtp:host', tipo: 'Texto', valor: 'a' }).size).toBe(1); // Cambia cómo se escribe la clave.
  expect(apuntar(nada, entradas, { clave: 'Token', tipo: 'Secreto', valor: 'x' }).size).toBe(1); // De un secreto no se sabe si es el mismo.
  expect(apuntar(nada, entradas, { clave: 'Base', tipo: 'Texto', valor: 'a' }).size).toBe(1); // Sobrescribir con el mismo valor sí es un cambio.
  expect(apuntar(nada, entradas, { clave: 'Base', tipo: 'Texto', quitar: true }).size).toBe(0);
  expect(apuntar(nada, entradas, { clave: 'Fuera', tipo: 'Excluida', excluir: true }).size).toBe(0);
  expect(apuntar(nada, entradas, { clave: 'Fuera', tipo: 'Excluida', quitar: true }).size).toBe(1);
});

test('la tabla junta lo publicado y lo pendiente, ordenado y filtrado sin distinguir mayúsculas', () => {
  const p = apuntar(apuntar(nada, entradas, { clave: 'Ahora', tipo: 'Texto', valor: '1' }), entradas, { clave: 'TOKEN', tipo: 'Secreto', valor: 'x' });
  expect(filas(entradas, p, '').map(f => [f.entrada?.clave, f.cambio?.clave])).toEqual([[undefined, 'Ahora'], ['Base', undefined], ['Fuera', undefined], ['Smtp:Host', undefined], ['Token', 'TOKEN']]);
  expect(filas(entradas, p, ' SMTP ')).toHaveLength(1);
});

test('comprueba claves, números y JSON', () => {
  for (const clave of ['Smtp:Host', 'a.b-c_d']) comprobarClave(clave);
  for (const clave of ['', 'a:', 'año', 'a b']) expect(() => comprobarClave(clave)).toThrow('La clave solo admite');
  expect(comprobarValor('Numero', ' 3.5 ')).toBe('3.5');
  expect(() => comprobarValor('Numero', '"3"')).toThrow('No es un número');
  expect(() => comprobarValor('Json', '{')).toThrow('El JSON no es válido.');
  expect(() => comprobarValor('Json', '3')).toThrow('Debe ser un objeto o una lista.');
  expect(comprobarValor('Texto', ' tal cual ')).toBe(' tal cual ');
});

test('un flag con segmentos se escribe y se resume', () => {
  const datos = new FormData();
  for (const [k, v] of Object.entries({ modo: 'segmentos', porcentaje: '12.5', usuarios: 'ana\n\n luis ', reglas: 'plan=pro, empresa\nurl=a=b' })) datos.set(k, v);
  const valor = leerFlag(datos);
  expect(JSON.parse(valor)).toEqual({ porcentaje: 12.5, usuarios: ['ana', 'luis'], reglas: [{ atributo: 'plan', valores: ['pro', 'empresa'] }, { atributo: 'url', valores: ['a=b'] }] });
  expect(resumenFlag(valor)).toBe('12.5 % · 2 usuarios · plan = pro, empresa · url = a=b');
  datos.set('reglas', 'plan=');
  expect(() => leerFlag(datos)).toThrow('La regla «plan=» debe ser atributo=valor1,valor2.');
  datos.set('modo', 'false');
  expect(leerFlag(datos)).toBe('false');
});
