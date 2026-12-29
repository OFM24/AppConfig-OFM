// Panel de AppConfig. Sin dependencias: el texto se inserta siempre como nodos, nunca como HTML.
const raiz = document.getElementById('app');
const TIPOS = { Texto: 'Texto', Numero: 'Número', Json: 'JSON', Flag: 'Feature flag', Secreto: 'Secreto' };
const MENSAJES = {
  'sso-error': 'No se ha podido entrar con el SSO. Prueba otra vez o usa tu contraseña.',
  'sso-sin-cuenta': 'Tu usuario del SSO no puede entrar aquí. Si ya tienes cuenta, entra con tu contraseña y vincúlalo en «Mi cuenta».',
  'sso-ocupado': 'Ese usuario del SSO ya está vinculado a otra cuenta.'
};
let yo = null;
let conSso = false;
let sinPublicar = false; // Hay cambios en la tabla que se perderían al salir.
let hashActual = location.hash;
let ultimaPagina = null;

// ---------- Utilidades ----------

function h(etiqueta, atributos = {}, ...hijos) {
  const nodo = document.createElement(etiqueta);
  for (const [nombre, valor] of Object.entries(atributos ?? {})) {
    if (valor === null || valor === undefined || valor === false) continue;
    if (nombre.startsWith('on')) nodo.addEventListener(nombre.slice(2), valor);
    else if (nombre === 'value' || nombre === 'checked') nodo[nombre] = valor;
    else nodo.setAttribute(nombre, valor === true ? '' : valor);
  }
  nodo.append(...hijos.flat(Infinity).filter(x => x !== null && x !== undefined && x !== false));
  return nodo;
}

function icono(nombre, titulo) {
  const espacio = 'http://www.w3.org/2000/svg', svg = document.createElementNS(espacio, 'svg'), uso = document.createElementNS(espacio, 'use');
  svg.setAttribute('class', 'icono');
  if (titulo) { svg.setAttribute('role', 'img'); svg.setAttribute('aria-label', titulo); } else svg.setAttribute('aria-hidden', 'true');
  uso.setAttribute('href', 'iconos.svg#' + nombre);
  svg.append(uso);
  return svg;
}

const vacio = (...contenido) => h('div', { class: 'panel vacio' }, icono('vacio'), h('p', {}, contenido));

class ErrorApi extends Error {
  constructor(estado, mensaje) { super(mensaje); this.estado = estado; }
}

async function api(metodo, ruta, cuerpo) {
  let respuesta;
  try {
    respuesta = await fetch('/api' + ruta, {
      method: metodo,
      headers: { 'X-Requested-With': 'panel', ...(cuerpo ? { 'Content-Type': 'application/json' } : {}) },
      body: cuerpo ? JSON.stringify(cuerpo) : undefined
    });
  } catch { throw new ErrorApi(0, 'No se puede conectar con el servidor.'); }
  if (respuesta.ok) return respuesta.status === 204 ? null : respuesta.json();
  if (respuesta.status === 401 && yo) { yo = null; sinPublicar = false; pintarAcceso('La sesión ha caducado.'); }
  const problema = await respuesta.json().catch(() => null);
  throw new ErrorApi(respuesta.status, problema?.detail
    ?? (respuesta.status === 429 ? 'Demasiados intentos. Espera un minuto.' : `Error ${respuesta.status}.`));
}

function avisar(texto, error = false) {
  const nodo = h('div', { class: error ? 'error' : '' }, texto);
  document.getElementById('avisos').append(nodo);
  setTimeout(() => nodo.remove(), error ? 8000 : 4000);
}

/** Ejecuta una acción de un botón: lo desactiva mientras dura y muestra el error si falla. */
const accion = hacer => async evento => {
  const boton = evento.currentTarget;
  boton.disabled = true;
  try { await hacer(evento); } catch (error) { avisar(error.message, true); } finally { boton.disabled = false; }
};

const fecha = texto => texto ? new Date(texto).toLocaleString('es', { dateStyle: 'medium', timeStyle: 'short' }) : '—';
const ruta = (...partes) => '/' + partes.map(encodeURIComponent).join('/');
const campo = (texto, control) => h('label', {}, texto, control);
const tabla = (columnas, filas) => h('div', { class: 'panel tabla' }, h('table', {},
  h('thead', {}, h('tr', {}, columnas.map(c => h('th', { scope: 'col' }, c)))), h('tbody', {}, filas)));

/** Diálogo con formulario. `enviar` recibe los datos; si falla, el diálogo sigue abierto con el error. */
function dialogo({ titulo, cuerpo, boton, peligro, enviar, cerrarTexto = 'Cancelar' }) {
  const error = h('p', { class: 'error', role: 'alert' });
  const formulario = h('form', {
    onsubmit: async evento => {
      evento.preventDefault();
      const principal = formulario.querySelector('[type=submit]');
      principal.disabled = true;
      error.textContent = '';
      try { await enviar(new FormData(formulario)); caja.close(); }
      catch (e) { error.textContent = e.message; }
      finally { principal.disabled = false; }
    }
  }, h('h2', {}, titulo), cuerpo, error, h('div', { class: 'fin' },
    h('button', { type: 'button', onclick: () => caja.close() }, cerrarTexto),
    boton && h('button', { type: 'submit', class: peligro ? 'peligro' : 'principal' }, boton)));
  const caja = h('dialog', { onclose: () => caja.remove() }, formulario);
  document.body.append(caja);
  caja.showModal();
  return caja;
}

function mostrarValorUnico(titulo, texto, valor) {
  dialogo({
    titulo, cerrarTexto: 'Cerrar',
    cuerpo: [h('p', { class: 'suave' }, texto), h('textarea', { readonly: true, 'aria-label': titulo, value: valor }),
      h('div', {}, h('button', { type: 'button', onclick: accion(async () => { await navigator.clipboard.writeText(valor); avisar('Copiado.'); }) }, icono('copiar'), 'Copiar'))]
  });
}

// ---------- Marco y navegación ----------

function pintar(...contenido) {
  const llega = ultimaPagina !== location.hash; // La entrada se anima al cambiar de página, no al refrescarla.
  ultimaPagina = location.hash;
  const seccion = location.hash.split('/')[1] || 'proyectos';
  const enlace = (destino, texto) => h('a', { href: '#/' + destino, 'aria-current': seccion === destino && 'page' }, texto);
  raiz.replaceChildren(
    h('header', { class: 'cabecera' },
      h('a', { class: 'marca', href: '#/proyectos' }, h('img', { src: 'icono.svg', alt: '' }), 'AppConfig'),
      h('nav', { 'aria-label': 'Principal' }, enlace('proyectos', 'Proyectos'), yo.esAdmin && enlace('usuarios', 'Usuarios'), yo.esAdmin && enlace('auditoria', 'Auditoría')),
      h('a', { href: '#/cuenta', 'aria-current': seccion === 'cuenta' && 'page' }, yo.nombre),
      h('button', { class: 'enlace', onclick: accion(salir) }, icono('salir'), 'Salir')),
    h('main', { class: llega && 'entra' }, avisos(), contenido));
}

let pendiente = { keys: [], propuestas: [] };

function avisos() {
  const { keys, propuestas } = pendiente;
  const dias = k => Math.max(0, Math.ceil((new Date(k.expira) - Date.now()) / 864e5));
  return [
    propuestas.map(p => h('div', { class: 'panel aviso' }, p.pendientes === 1 ? 'Hay 1 propuesta por revisar en ' : `Hay ${p.pendientes} propuestas por revisar en `,
      h('a', { href: '#' + ruta('proyectos', p.proyecto, p.entorno, 'propuestas') }, `${p.proyecto}/${p.entorno}`))),
    keys.length > 0 && h('div', { class: 'panel aviso' }, 'API keys que caducan pronto: ', keys.slice(0, 5).map((k, i) => [i > 0 && ', ',
      h('a', { href: '#' + ruta('proyectos', k.proyecto, k.entorno, 'keys') }, `${k.nombre} (${k.proyecto}/${k.entorno})`), dias(k) === 1 ? ' en 1 día' : ` en ${dias(k)} días`]),
      keys.length > 5 && ` y ${keys.length - 5} más`),
    yo.esAdmin && !yo.segundoFactor && h('div', { class: 'panel aviso' }, 'Tu cuenta de administrador no tiene segundo factor. ', h('a', { href: '#/cuenta' }, 'Actívalo'))];
}

async function navegar() {
  const [, seccion = 'proyectos', ...partes] = location.hash.split('/').map(decodeURIComponent);
  if (seccion === 'acceso') {
    // Vuelta del SSO. Se limpia la dirección para que recargar no repita el mensaje.
    history.replaceState(null, '', location.pathname);
    hashActual = location.hash;
    if (partes[0] === 'codigo') return pintarCodigo();
    if (yo) avisar(MENSAJES[partes[0]] ?? MENSAJES['sso-error'], true);
    else return pintarAcceso(MENSAJES[partes[0]] ?? '');
  }
  if (!yo) return pintarAcceso();
  try {
    pendiente = await api('GET', '/avisos');
    if (seccion === 'usuarios') await paginaUsuarios();
    else if (seccion === 'auditoria') await paginaAuditoria();
    else if (seccion === 'cuenta') await paginaCuenta();
    else if (seccion === 'proyectos' && partes[0]) await paginaProyecto(...partes);
    else await paginaProyectos();
  } catch (error) {
    if (yo) pintar(vacio(error.message));
  }
}

window.addEventListener('hashchange', () => {
  if (location.hash === hashActual) return;
  if (sinPublicar && !confirm('Hay cambios sin publicar. ¿Salir y descartarlos?')) { location.hash = hashActual; return; }
  sinPublicar = false;
  hashActual = location.hash;
  navegar();
});
window.addEventListener('beforeunload', evento => { if (sinPublicar) evento.preventDefault(); });

async function paginaCuenta() {
  yo = await api('GET', '/sesion');
  const bloque = (titulo, estado, texto, ...botones) => h('div', { class: 'panel relleno bloque' }, h('div', { class: 'fila' }, h('h2', { class: 'crece' }, titulo), estado && h('span', { class: 'etiqueta fuerte' }, estado)),
    h('p', { class: 'suave' }, texto), h('div', { class: 'fila' }, botones));
  pintar(h('h1', {}, 'Mi cuenta'),
    bloque('Segundo factor', yo.segundoFactor && 'Activo', 'Además de la contraseña, un código de tu aplicación de autenticación.',
      yo.segundoFactor ? h('button', { class: 'peligro', onclick: quitarSegundoFactor }, 'Quitar') : h('button', { class: 'principal', onclick: accion(activarSegundoFactor) }, 'Activar')),
    (conSso || yo.sso) && bloque('SSO', yo.sso && 'Vinculado', 'Entra con tu usuario del SSO, sin la contraseña de aquí.',
      yo.sso ? yo.conPassword && h('button', { onclick: accion(async () => { await api('DELETE', '/cuenta/sso'); await navegar(); }) }, 'Desvincular')
        : h('a', { class: 'boton', href: '/api/sso/vincular' }, 'Vincular')),
    yo.conPassword && bloque('Contraseña', null, 'Al cambiarla se cierran todas tus sesiones.', h('button', { onclick: cambiarPassword }, 'Cambiar')));
}

/** Dibuja el código a partir de filas de unos y ceros. */
function codigoQr(filas) {
  const espacio = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(espacio, 'svg');
  svg.setAttribute('viewBox', `0 0 ${filas[0].length} ${filas.length}`);
  svg.setAttribute('class', 'qr');
  svg.setAttribute('role', 'img');
  svg.setAttribute('aria-label', 'Código QR para la aplicación de autenticación');
  const trazo = document.createElementNS(espacio, 'path');
  trazo.setAttribute('d', filas.flatMap((fila, y) => [...fila].map((c, x) => c === '1' ? `M${x} ${y}h1v1h-1z` : '')).join(''));
  svg.append(trazo);
  return svg;
}

const campoCodigo = (texto = 'Código de 6 dígitos') => campo(texto, h('input', { name: 'valor', required: true, autocomplete: 'one-time-code', maxlength: 20, class: 'mono' }));

async function activarSegundoFactor() {
  const { secreto, qr } = await api('POST', '/cuenta/2fa');
  dialogo({
    titulo: 'Activar segundo factor', boton: 'Activar',
    cuerpo: [h('p', {}, 'Escanea el código con tu aplicación de autenticación y escribe el número que muestre.'), codigoQr(qr),
      h('p', { class: 'suave pequeno' }, 'Si no puedes escanearlo, escribe esta clave: ', h('span', { class: 'mono' }, secreto.match(/.{4}/g).join(' '))), campoCodigo()],
    enviar: async datos => {
      const { recuperacion } = await api('POST', '/cuenta/2fa/activar', { valor: datos.get('valor') });
      await navegar();
      mostrarValorUnico('Códigos de recuperación', 'Guárdalos: cada uno sirve una vez para entrar si pierdes el móvil. No se volverán a mostrar.', recuperacion.join('\n'));
    }
  });
}

function quitarSegundoFactor() {
  dialogo({
    titulo: 'Quitar segundo factor', boton: 'Quitar', peligro: true, cuerpo: campoCodigo('Código actual o de recuperación'),
    enviar: async datos => { await api('POST', '/cuenta/2fa/quitar', { valor: datos.get('valor') }); await navegar(); }
  });
}

async function salir() {
  if (sinPublicar && !confirm('Hay cambios sin publicar. ¿Salir y descartarlos?')) return;
  await api('DELETE', '/sesion');
  yo = null;
  sinPublicar = false;
  pintarAcceso();
}

function cambiarPassword() {
  dialogo({
    titulo: 'Cambiar contraseña', boton: 'Cambiar',
    cuerpo: [h('p', { class: 'suave' }, 'Se cerrarán todas tus sesiones.'),
      campo('Contraseña actual', h('input', { type: 'password', name: 'actual', required: true, autocomplete: 'current-password' })),
      campo('Contraseña nueva (mínimo 12 caracteres)', h('input', { type: 'password', name: 'nueva', required: true, minlength: 12, autocomplete: 'new-password' }))],
    enviar: async datos => {
      await api('POST', '/sesion/password', Object.fromEntries(datos));
      yo = null;
      sinPublicar = false;
      pintarAcceso('Contraseña cambiada. Entra con la nueva.');
    }
  });
}

async function entrar(respuesta) {
  if (respuesta.codigoPendiente) return pintarCodigo();
  yo = respuesta;
  await navegar();
}

function pintarCodigo() {
  const error = h('p', { class: 'error', role: 'alert' });
  raiz.replaceChildren(h('div', { class: 'acceso' }, h('div', {}, h('h1', {}, 'Segundo factor'), h('p', { class: 'lema' }, 'Escribe el código de tu aplicación de autenticación, o uno de recuperación.')), h('form', {
    onsubmit: async evento => {
      evento.preventDefault();
      const boton = evento.target.querySelector('button');
      boton.disabled = true;
      try { await entrar(await api('POST', '/sesion/codigo', Object.fromEntries(new FormData(evento.target)))); }
      catch (e) { error.textContent = e.message; }
      finally { boton.disabled = false; }
    }
  }, campoCodigo('Código'), error,
    h('button', { class: 'principal' }, 'Continuar'), h('button', { type: 'button', class: 'enlace', onclick: () => pintarAcceso() }, 'Volver'))));
  raiz.querySelector('input').focus();
}

function pintarAcceso(mensaje = '') {
  document.querySelectorAll('dialog').forEach(d => d.close());
  const error = h('p', { class: 'error', role: 'alert' }, mensaje);
  raiz.replaceChildren(h('div', { class: 'acceso' }, h('div', {}, h('h1', {}, 'AppConfig'), h('p', { class: 'lema' }, 'La configuración de tus aplicaciones, en un solo sitio.')), h('form', {
    onsubmit: async evento => {
      evento.preventDefault();
      const boton = evento.target.querySelector('button');
      const datos = Object.fromEntries(new FormData(evento.target));
      boton.disabled = true;
      try { await entrar(await api('POST', '/sesion', datos)); }
      catch (e) { error.textContent = e.message; }
      finally { boton.disabled = false; }
    }
  }, campo('Usuario', h('input', { name: 'usuario', required: true, autocomplete: 'username', autofocus: true })),
    campo('Contraseña', h('input', { name: 'password', type: 'password', required: true, autocomplete: 'current-password' })),
    error, h('button', { class: 'principal' }, 'Entrar'), conSso && h('a', { class: 'boton', href: '/api/sso/entrar' }, 'Entrar con el SSO'))));
}

// ---------- Proyectos ----------

async function paginaProyectos() {
  const proyectos = await api('GET', '/proyectos');
  pintar(
    h('div', { class: 'fila' }, h('h1', { class: 'crece titular' }, 'Proyectos'), yo.esAdmin && h('button', { class: 'principal', onclick: nuevoProyecto }, 'Nuevo proyecto')),
    proyectos.length === 0
      ? vacio(yo.esAdmin ? 'Aún no hay proyectos. Crea el primero para empezar.' : 'No tienes acceso a ningún proyecto. Pídeselo a un administrador.')
      : h('div', { class: 'proyectos' }, proyectos.map(p => h('a', { class: 'panel', href: '#' + ruta('proyectos', p.clave) },
        h('div', {}, h('h2', {}, p.nombre), h('span', { class: 'mono suave' }, p.clave)),
        h('div', { class: 'fila' }, p.entornos.map(e => h('span', { class: 'etiqueta' }, e.nombre)))))));
}

function nuevoProyecto() {
  dialogo({
    titulo: 'Nuevo proyecto', boton: 'Crear',
    cuerpo: [campo('Nombre', h('input', { name: 'nombre', required: true, maxlength: 100 })),
      campo('Clave (para las URL; no se puede cambiar)', h('input', { name: 'clave', required: true, maxlength: 50, pattern: '[a-z0-9]+(-[a-z0-9]+)*', placeholder: 'mi-app' })),
      h('p', { class: 'suave pequeno' }, 'Se crea con los entornos base, dev, staging y prod.')],
    enviar: async datos => {
      const creado = await api('POST', '/proyectos', Object.fromEntries(datos));
      location.hash = '#' + ruta('proyectos', creado.clave);
    }
  });
}

async function paginaProyecto(clave, nombreEntorno, vista = 'valores') {
  const proyecto = (await api('GET', '/proyectos')).find(p => p.clave === clave);
  if (!proyecto) throw new Error('El proyecto no existe o no tienes acceso.');
  const entorno = proyecto.entornos.find(e => e.nombre === nombreEntorno) ?? proyecto.entornos[0];
  const destino = (e, v) => '#' + ruta('proyectos', clave, e, v);
  const pestana = (v, texto) => h('a', { href: destino(entorno.nombre, v), 'aria-current': v === vista && 'page' }, texto);
  const base = `/proyectos/${encodeURIComponent(clave)}/entornos/${encodeURIComponent(entorno.nombre)}`;
  const vistas = { valores: vistaValores, historial: vistaHistorial, keys: vistaKeys, propuestas: vistaPropuestas, comparar: vistaComparar, reglas: vistaReglas };
  const contenido = await (vistas[vista] ?? vistaValores)(base, entorno, proyecto);
  pintar(
    h('div', { class: 'fila' },
      h('div', { class: 'crece' }, h('h1', {}, proyecto.nombre), h('span', { class: 'mono suave' }, clave)),
      yo.esAdmin && h('button', { onclick: () => nuevoEntorno(clave) }, 'Añadir entorno'),
      yo.esAdmin && h('button', { class: 'peligro', onclick: () => borrarProyecto(clave) }, 'Borrar proyecto')),
    h('nav', { class: 'pestanas', 'aria-label': 'Entornos' }, proyecto.entornos.map(e =>
      h('a', { href: destino(e.nombre, vista), 'aria-current': e === entorno && 'page', title: e.protegido && 'Otra persona aprueba los cambios' }, e.nombre, e.protegido && [' ', icono('candado', 'Protegido')]))),
    h('nav', { class: 'fila pequeno', 'aria-label': 'Vistas' }, pestana('valores', 'Valores'), pestana('historial', 'Historial'), pestana('propuestas', 'Propuestas'), proyecto.entornos.length > 1 && pestana('comparar', 'Comparar'),
      yo.esAdmin && pestana('keys', 'API keys'), yo.esAdmin && pestana('reglas', 'Reglas del proyecto'),
      h('span', { class: 'suave' }, entorno.esBase ? 'Los demás entornos heredan estos valores.' : 'Hereda de base lo que no defina aquí.')),
    contenido);
}

function nuevoEntorno(clave) {
  dialogo({
    titulo: 'Añadir entorno', boton: 'Añadir',
    cuerpo: campo('Nombre', h('input', { name: 'nombre', required: true, maxlength: 50, pattern: '[a-z0-9]+(-[a-z0-9]+)*', placeholder: 'qa' })),
    enviar: async datos => {
      await api('POST', ruta('proyectos', clave, 'entornos'), Object.fromEntries(datos));
      location.hash = '#' + ruta('proyectos', clave, datos.get('nombre'));
    }
  });
}

function borrarProyecto(clave) {
  dialogo({
    titulo: 'Borrar proyecto', boton: 'Borrar para siempre', peligro: true,
    cuerpo: [h('p', {}, 'Se borran todos sus valores, su historial y sus API keys. Las aplicaciones que lo usen dejarán de recibir configuración. No se puede deshacer.'),
      campo(`Escribe ${clave} para confirmar`, h('input', { name: 'confirmar', required: true, autocomplete: 'off' }))],
    enviar: async datos => {
      await api('DELETE', ruta('proyectos', clave) + '?confirmar=' + encodeURIComponent(datos.get('confirmar')));
      sinPublicar = false;
      location.hash = '#/proyectos';
    }
  });
}

// ---------- Valores ----------

async function vistaValores(base, entorno) {
  const editable = entorno.nivel === 'Editor';
  let actual = await api('GET', base + '/config');
  const pendientes = new Map(); // clave en minúsculas → { clave, tipo, valor }, { clave, tipo, quitar: true } o { clave, tipo, excluir: true }
  const id = clave => clave.toLowerCase();
  const cuerpo = h('div');
  const barra = h('div', { class: 'barra', hidden: true });
  const buscador = h('input', { type: 'search', placeholder: 'Buscar clave…', 'aria-label': 'Buscar clave', oninput: refrescar });

  function apuntar(cambio) {
    const original = actual.entradas.find(e => id(e.clave) === id(cambio.clave));
    const propia = original && !original.heredada;
    // Deshacer un cambio a mano equivale a no tenerlo.
    const igual = cambio.quitar ? !propia : cambio.excluir ? original?.tipo === 'Excluida'
      : propia && original.clave === cambio.clave && original.tipo === cambio.tipo && cambio.tipo !== 'Secreto' && original.valor === cambio.valor;
    if (igual) pendientes.delete(id(cambio.clave)); else pendientes.set(id(cambio.clave), cambio);
    refrescar();
  }

  function filas() {
    const todas = new Map(actual.entradas.map(e => [id(e.clave), { entrada: e }]));
    for (const [k, cambio] of pendientes) todas.set(k, { entrada: todas.get(k)?.entrada, cambio });
    const filtro = id(buscador.value.trim());
    return [...todas].filter(([k]) => k.includes(filtro)).sort(([a], [b]) => a < b ? -1 : 1).map(([, f]) => f);
  }

  function pintarValor(clave, tipo, valor, oculto) {
    if (tipo === 'Secreto') return oculto ? '••••••••' : valor;
    if (tipo === 'Flag' && valor.startsWith('{')) return resumenFlag(valor);
    if (tipo !== 'Flag') return valor === '' ? h('span', { class: 'suave' }, '(vacío)') : valor;
    return h('input', { type: 'checkbox', class: 'interruptor', role: 'switch', 'aria-label': clave, checked: valor === 'true', disabled: !editable,
      onchange: evento => apuntar({ clave, tipo, valor: String(evento.target.checked) }) });
  }

  function fila({ entrada, cambio }) {
    if (entrada?.tipo === 'Excluida' && !cambio) return h('tr', { class: 'quitada' }, h('td', { class: 'mono clave' }, entrada.clave),
      h('td', {}, entrada.tipoBase && h('span', { class: 'etiqueta' }, TIPOS[entrada.tipoBase])), h('td', { class: 'valor suave' }, 'La aplicación no la recibe'),
      h('td', {}, h('span', { class: 'etiqueta fuerte' }, 'Excluida')),
      h('td', { class: 'acciones' }, editable && h('button', { class: 'enlace', onclick: () => apuntar({ clave: entrada.clave, tipo: entrada.tipo, quitar: true }) }, 'Volver a heredar')));
    const quitada = cambio?.quitar || cambio?.excluir;
    const visible = cambio && !quitada ? cambio : entrada;
    const heredada = entrada?.heredada && !cambio;
    const sobrescribe = !entorno.esBase && (entrada?.sobrescribe || (entrada?.heredada && cambio));
    const origen = cambio?.excluir ? 'Se excluirá' : quitada ? (entrada.tipo === 'Excluida' || entrada.sobrescribe ? 'Volverá a heredar' : 'Se quitará')
      : cambio ? 'Sin publicar' : heredada ? 'Heredado de base' : sobrescribe ? 'Sobrescribe base' : 'Propio';
    return h('tr', { class: [cambio && 'pendiente', quitada && 'quitada'].filter(Boolean).join(' ') },
      h('td', { class: 'mono clave' }, visible.clave),
      h('td', {}, h('span', { class: 'etiqueta' }, TIPOS[visible.tipo] ?? TIPOS[entrada.tipoBase] ?? '—')),
      h('td', { class: 'valor' }, visible.tipo === 'Excluida' ? '' : pintarValor(visible.clave, visible.tipo, visible.valor, true)),
      h('td', {}, h('span', { class: heredada ? 'etiqueta' : 'etiqueta fuerte' }, origen)),
      h('td', { class: 'acciones' }, editable && [
        cambio && h('button', { class: 'enlace', onclick: () => { pendientes.delete(id(visible.clave)); refrescar(); } }, 'Deshacer'),
        !cambio && !heredada && visible.tipo === 'Secreto' && h('button', { class: 'enlace', onclick: accion(() => revelar(visible.clave)) }, 'Ver'),
        !quitada && h('button', { class: 'enlace', onclick: () => editar(visible, entrada) }, heredada ? 'Sobrescribir' : 'Editar'),
        !cambio && !heredada && h('button', { class: 'enlace peligro', onclick: () => apuntar({ clave: visible.clave, tipo: visible.tipo, quitar: true }) },
          entrada.sobrescribe ? 'Heredar' : 'Quitar'),
        !cambio && heredada && !entorno.esBase && h('button', { class: 'enlace peligro', onclick: () => apuntar({ clave: visible.clave, tipo: visible.tipo, excluir: true }) }, 'Excluir')]));
  }

  async function revelar(clave) {
    const { valor } = await api('POST', base + '/secretos/revelar', { clave });
    mostrarValorUnico(clave, 'La consulta ha quedado registrada en la auditoría.', valor);
  }

  function editar(visible, entrada) {
    // El tipo lo fija la base cuando la clave existe allí.
    const tipoFijo = entrada && (entrada.heredada || entrada.sobrescribe);
    const zona = h('div');
    const tipo = h('select', { name: 'tipo', disabled: tipoFijo, onchange: () => pintarControl('') }, Object.entries(TIPOS).map(([v, t]) => h('option', { value: v }, t)));
    tipo.value = visible?.tipo ?? 'Texto';
    const pintarControl = valor => zona.replaceChildren(campo('Valor',
      tipo.value === 'Flag' ? controlFlag(valor)
        : tipo.value === 'Secreto' ? h('input', { name: 'valor', type: 'password', autocomplete: 'new-password', required: true, placeholder: visible ? 'Escribe el valor nuevo' : '' })
          : tipo.value === 'Numero' ? h('input', { name: 'valor', inputmode: 'decimal', required: true, value: valor })
            : h('textarea', { name: 'valor', value: valor, spellcheck: 'false' })));
    pintarControl(visible && visible.tipo !== 'Secreto' ? visible.valor : '');
    dialogo({
      titulo: visible ? visible.clave : 'Nueva clave', boton: 'Aceptar',
      cuerpo: [!visible && campo('Clave', h('input', { name: 'clave', class: 'mono', required: true, maxlength: 200, autocomplete: 'off', placeholder: 'Smtp:Host' })),
        campo('Tipo', tipo), ['Texto', 'Secreto'].includes(tipo.value) && h('p', { class: 'suave pequeno' }, 'Puedes usar otra clave escribiendo ${Clave}. Para escribirlo tal cual: $${Clave}.'), tipoFijo && h('p', { class: 'suave pequeno' }, 'El tipo es el mismo que en base.'), zona],
      enviar: datos => {
        const clave = visible?.clave ?? datos.get('clave').trim();
        if (!/^[A-Za-z0-9_]+([.:\-][A-Za-z0-9_]+)*$/.test(clave)) throw new Error('La clave solo admite letras sin acentos, números y . _ : - entre medias.');
        if (!visible && (pendientes.has(id(clave)) || actual.entradas.some(e => id(e.clave) === id(clave)))) throw new Error('Esa clave ya existe.');
        let valor = tipo.value === 'Flag' ? leerFlag(datos) : datos.get('valor');
        if (tipo.value === 'Numero' || tipo.value === 'Json') {
          valor = valor.trim();
          let leido;
          try { leido = JSON.parse(valor); } catch { throw new Error(tipo.value === 'Json' ? 'El JSON no es válido.' : 'No es un número válido.'); }
          if (tipo.value === 'Numero' ? typeof leido !== 'number' : leido === null || typeof leido !== 'object') throw new Error(tipo.value === 'Json' ? 'Debe ser un objeto o una lista.' : 'No es un número válido.');
        }
        apuntar({ clave, tipo: tipo.value, valor });
      }
    });
  }

  async function publicar() {
    const comentario = barra.querySelector('input').value.trim() || null;
    const cambios = [...pendientes.values()];
    try {
      const { version, propuesta } = await api('POST', base + '/versiones', { versionEsperada: actual.version, comentario, cambios });
      avisar(propuesta ? 'Propuesta enviada. Se publicará cuando otra persona la apruebe.' : `Publicada la versión ${version}.`);
    } catch (error) {
      if (error.estado !== 409) throw error;
      // Alguien se ha adelantado: se recargan los valores y se conservan los cambios para revisarlos.
      actual = await api('GET', base + '/config');
      refrescar();
      throw new Error('Alguien ha publicado antes que tú. Se han cargado sus valores y se conservan tus cambios: revísalos y publica de nuevo.');
    }
    pendientes.clear();
    actual = await api('GET', base + '/config');
    refrescar();
  }

  function refrescar() {
    const visibles = filas();
    cuerpo.replaceChildren(visibles.length === 0
      ? vacio(buscador.value ? 'Ninguna clave coincide.' : editable ? 'Aún no hay claves. Añade la primera.' : 'Aún no hay claves.')
      : tabla(['Clave', 'Tipo', 'Valor', 'Origen', ''], visibles.map(fila)));
    version.textContent = actual.version === 0 ? 'Sin publicar' : `Versión ${actual.version}`;
    sinPublicar = pendientes.size > 0;
    barra.hidden = !sinPublicar;
    if (!sinPublicar) barra.replaceChildren();
    else if (!barra.firstChild) barra.append(h('div', { class: 'fila' }, h('strong', { class: 'cuenta' }),
      h('input', { class: 'crece', maxlength: 500, placeholder: 'Qué cambia y por qué (opcional)', 'aria-label': 'Comentario' }),
      h('button', { onclick: () => { pendientes.clear(); refrescar(); } }, 'Descartar'),
      h('button', { class: 'principal', onclick: accion(publicar) }, `${actual.protegido ? 'Proponer' : 'Publicar'} en ${entorno.nombre}`)));
    if (sinPublicar) barra.querySelector('.cuenta').textContent = pendientes.size === 1 ? '1 cambio' : `${pendientes.size} cambios`;
  }

  const version = h('span', { class: 'etiqueta fuerte' });
  refrescar();
  return [h('div', { class: 'fila' }, h('div', { class: 'crece' }, buscador), version,
    editable ? h('button', { class: 'principal', onclick: () => editar(null, null) }, 'Añadir clave') : h('span', { class: 'etiqueta' }, 'Solo lectura')), cuerpo, barra];
}

// ---------- Flags con segmentos ----------

function resumenFlag(valor) {
  const { porcentaje = 0, usuarios = [], reglas = [] } = JSON.parse(valor);
  return [`${porcentaje} %`, usuarios.length && `${usuarios.length} ${usuarios.length === 1 ? 'usuario' : 'usuarios'}`, ...reglas.map(r => `${r.atributo} = ${r.valores.join(', ')}`)].filter(Boolean).join(' · ');
}

function controlFlag(valor) {
  const s = valor?.startsWith('{') ? JSON.parse(valor) : null;
  const detalle = h('div', { class: 'bloque', hidden: !s },
    campo('Porcentaje de usuarios', h('input', { name: 'porcentaje', type: 'number', min: 0, max: 100, step: 0.01, value: s?.porcentaje ?? 0 })),
    campo('Siempre para estos usuarios (uno por línea)', h('textarea', { name: 'usuarios', spellcheck: 'false', value: s?.usuarios?.join('\n') ?? '' })),
    campo('Siempre si cumple (una regla por línea: atributo=valor1,valor2)', h('textarea', { name: 'reglas', spellcheck: 'false', placeholder: 'plan=pro,empresa', value: s?.reglas?.map(r => `${r.atributo}=${r.valores.join(',')}`).join('\n') ?? '' })),
    h('p', { class: 'suave pequeno' }, 'Solo lo distinguen las aplicaciones que evalúan los flags con OpenFeature. Las demás lo reciben desactivado.'));
  const modo = h('select', { name: 'modo', onchange: () => { detalle.hidden = modo.value !== 'segmentos'; } },
    [['true', 'Activado'], ['false', 'Desactivado'], ['segmentos', 'Solo para algunos']].map(([v, t]) => h('option', { value: v }, t)));
  modo.value = s ? 'segmentos' : valor || 'true';
  return h('div', { class: 'bloque' }, modo, detalle);
}

function leerFlag(datos) {
  if (datos.get('modo') !== 'segmentos') return datos.get('modo');
  const lineas = nombre => datos.get(nombre).split('\n').map(l => l.trim()).filter(Boolean);
  const reglas = lineas('reglas').map(linea => {
    const [atributo, ...resto] = linea.split('=');
    const valores = resto.join('=').split(',').map(v => v.trim()).filter(Boolean);
    if (!atributo.trim() || valores.length === 0) throw new Error(`La regla «${linea}» debe ser atributo=valor1,valor2.`);
    return { atributo: atributo.trim(), valores };
  });
  return JSON.stringify({ porcentaje: Number(datos.get('porcentaje') || 0), usuarios: lineas('usuarios'), reglas });
}

// ---------- Propuestas ----------

async function vistaPropuestas(base, entorno, proyecto) {
  const propuestas = await api('GET', base + '/propuestas');
  const revisar = (p, verbo) => accion(async () => {
    const r = await api('POST', `${base}/propuestas/${p.id}/${verbo}`);
    avisar(r ? `Publicada la versión ${r.version}.` : p.mia ? 'Propuesta retirada.' : 'Propuesta rechazada.');
    await navegar();
  });
  const proteger = accion(async () => {
    await api('PUT', `${ruta('proyectos', proyecto.clave, 'entornos', entorno.nombre)}/proteccion`, { protegido: !entorno.protegido });
    await navegar();
  });
  return [
    h('div', { class: 'fila' }, h('p', { class: 'crece suave' }, entorno.protegido ? 'Los cambios de este entorno los aprueba otra persona antes de publicarse.' : 'Este entorno se publica sin aprobación.'),
      yo.esAdmin && h('button', { onclick: proteger }, entorno.protegido ? 'Dejar de exigir aprobación' : 'Exigir aprobación')),
    propuestas.length === 0 ? vacio('No hay propuestas.') : h('div', { class: 'panel' }, propuestas.map(p => h('div', { class: 'relleno bloque' },
      h('div', { class: 'fila' }, h('span', { class: p.estado === 'Pendiente' ? 'etiqueta fuerte' : 'etiqueta' }, p.estado),
        h('div', { class: 'crece' }, p.comentario ?? h('span', { class: 'suave' }, 'Sin comentario'),
          h('div', { class: 'suave pequeno' }, `${p.autor} · ${fecha(p.fecha)}`, p.revisor && ` · ${p.estado} por ${p.revisor}, ${fecha(p.fechaRevision)}`)),
        p.estado === 'Pendiente' && entorno.nivel === 'Editor' && [h('button', { onclick: revisar(p, 'rechazar') }, p.mia ? 'Retirar' : 'Rechazar'),
          !p.mia && h('button', { class: 'principal', onclick: revisar(p, 'aprobar') }, 'Aprobar y publicar')]),
      p.cambios && h('div', { class: 'diferencias' }, diferencias(p.cambios)))))];
}

// ---------- Comparar ----------

async function vistaComparar(base, entorno, proyecto) {
  const otros = proyecto.entornos.filter(e => e !== entorno);
  const zona = h('div', { class: 'bloque' });
  const anterior = proyecto.entornos[proyecto.entornos.indexOf(entorno) - 1];
  const selector = h('select', { 'aria-label': 'Comparar con', onchange: accion(cargar) }, otros.map(e => h('option', { value: e.nombre }, e.nombre)));
  selector.value = (anterior && !anterior.esBase ? anterior : otros.at(-1)).nombre;
  const mostrar = (tipo, valor) => tipo === null ? h('span', { class: 'suave' }, 'No existe') : tipo === 'Secreto' ? '••••••••' : tipo === 'Flag' && valor.startsWith('{') ? resumenFlag(valor) : valor;

  async function cargar() {
    const de = selector.value;
    const { versionDestino, diferencias: lista } = await api('GET', `${ruta('proyectos', proyecto.clave)}/comparar?de=${encodeURIComponent(de)}&a=${encodeURIComponent(entorno.nombre)}`);
    if (lista.length === 0) return zona.replaceChildren(vacio('Las aplicaciones reciben lo mismo en los dos entornos.'));
    const editable = entorno.nivel === 'Editor';
    const casillas = lista.map(d => h('input', { type: 'checkbox', 'aria-label': 'Copiar ' + d.clave, disabled: !d.copiable, onchange: () => { boton.disabled = !casillas.some(c => c.checked); } }));
    const boton = h('button', { class: 'principal', disabled: true, onclick: copiar }, `Copiar a ${entorno.nombre}`);
    zona.replaceChildren(tabla([editable && '', 'Clave', de, entorno.nombre].filter(c => c !== false), lista.map((d, i) => h('tr', {}, editable && h('td', {}, casillas[i]),
      h('td', { class: 'mono' }, d.clave), h('td', { class: 'valor' }, mostrar(d.tipoDe, d.de)), h('td', { class: 'valor' }, mostrar(d.tipoA, d.a))))), editable && h('div', { class: 'fila' }, boton) || '');

    function copiar() {
      const claves = lista.filter((_, i) => casillas[i].checked).map(d => d.clave);
      dialogo({
        titulo: `Copiar de ${de} a ${entorno.nombre}`, boton: entorno.protegido ? 'Proponer' : 'Publicar',
        cuerpo: [h('p', {}, `${entorno.nombre} quedará como ${de} en: `, h('span', { class: 'mono' }, claves.join(', '))), campo('Motivo (opcional)', h('input', { name: 'comentario', maxlength: 500 }))],
        enviar: async datos => {
          const { version, propuesta } = await api('POST', base + '/copiar', { de, versionEsperada: versionDestino, claves, comentario: datos.get('comentario').trim() || null });
          avisar(propuesta ? 'Propuesta enviada.' : `Publicada la versión ${version}.`);
          await navegar();
        }
      });
    }
  }
  await cargar();
  return [h('div', { class: 'fila' }, h('span', {}, `Comparar ${entorno.nombre} con`), h('div', {}, selector)), zona];
}

// ---------- Reglas ----------

async function vistaReglas(_base, _entorno, proyecto) {
  const destino = ruta('proyectos', proyecto.clave, 'reglas');
  const actual = await api('GET', destino);
  const guardar = async reglas => { await api('PUT', destino, { versionEsperada: actual.version, reglas }); await navegar(); };
  const describir = r => [r.obligatoria && 'Obligatoria', r.minimo !== null && `Mínimo ${r.minimo}`, r.maximo !== null && `Máximo ${r.maximo}`, r.valores && `Solo: ${r.valores.join(', ')}`, r.esquema && 'Esquema JSON'].filter(Boolean).join(' · ');
  const editar = r => dialogo({
    titulo: r?.clave ?? 'Nueva regla', boton: 'Guardar',
    cuerpo: [!r && campo('Clave', h('input', { name: 'clave', class: 'mono', required: true, maxlength: 200, autocomplete: 'off' })),
      h('label', { class: 'linea' }, h('input', { type: 'checkbox', name: 'obligatoria', checked: r?.obligatoria ?? false }), 'Obligatoria en todos los entornos'),
      h('div', { class: 'fila' }, h('div', { class: 'crece corto' }, campo('Mínimo', h('input', { name: 'minimo', type: 'number', step: 'any', value: r?.minimo ?? '' }))),
        h('div', { class: 'crece corto' }, campo('Máximo', h('input', { name: 'maximo', type: 'number', step: 'any', value: r?.maximo ?? '' })))),
      campo('Valores admitidos (uno por línea; vacío: cualquiera)', h('textarea', { name: 'valores', spellcheck: 'false', value: r?.valores?.join('\n') ?? '' })),
      campo('Esquema JSON (solo para claves JSON)', h('textarea', { name: 'esquema', spellcheck: 'false', value: r?.esquema ?? '' }))],
    enviar: async datos => {
      const numero = n => datos.get(n) === '' ? null : Number(datos.get(n));
      const valores = datos.get('valores').split('\n').map(v => v.trim()).filter(Boolean);
      const nueva = { clave: r?.clave ?? datos.get('clave').trim(), obligatoria: datos.has('obligatoria'), minimo: numero('minimo'), maximo: numero('maximo'), valores: valores.length ? valores : null, esquema: datos.get('esquema').trim() || null };
      await guardar([...actual.reglas.filter(x => x !== r), nueva]);
    }
  });
  return [h('div', { class: 'fila' }, h('p', { class: 'crece suave' }, 'Se comprueban al publicar en cualquier entorno del proyecto.'), h('button', { class: 'principal', onclick: () => editar(null) }, 'Nueva regla')),
    actual.problemas.length > 0 && h('div', { class: 'panel aviso' }, h('strong', {}, 'Ahora mismo no se cumple:'), h('ul', {}, actual.problemas.map(p => h('li', {}, h('strong', {}, p.entorno), ': ', p.mensaje)))),
    actual.reglas.length === 0 ? vacio('Este proyecto no tiene reglas.') : tabla(['Clave', 'Debe cumplir', ''], actual.reglas.map(r => h('tr', {},
      h('td', { class: 'mono' }, r.clave), h('td', {}, describir(r)), h('td', { class: 'acciones' }, h('button', { class: 'enlace', onclick: () => editar(r) }, 'Editar'),
        h('button', { class: 'enlace peligro', onclick: accion(() => guardar(actual.reglas.filter(x => x !== r))) }, 'Quitar')))))];
}

// ---------- Historial ----------

async function vistaHistorial(base, entorno) {
  let versiones = await api('GET', base + '/versiones');
  if (versiones.length === 0) return vacio('Todavía no se ha publicado nada en este entorno.');
  const vigente = versiones[0].numero;
  const lista = h('div', { class: 'panel' });
  const mas = h('button', { onclick: accion(async () => agregar(await api('GET', `${base}/versiones?anterioresA=${versiones.at(-1).numero}`))) }, 'Ver anteriores');

  function agregar(nuevas) {
    versiones = nuevas.length ? nuevas : versiones;
    lista.append(...nuevas.map(version));
    mas.hidden = nuevas.length < 50;
  }

  function version(v) {
    const detalle = h('div', { class: 'diferencias', hidden: true });
    const ver = h('button', { class: 'enlace', 'aria-expanded': 'false', onclick: accion(async () => {
      if (!detalle.firstChild) detalle.append(...diferencias((await api('GET', `${base}/versiones/${v.numero}`)).cambios));
      detalle.hidden = !detalle.hidden;
      ver.setAttribute('aria-expanded', String(!detalle.hidden));
      ver.textContent = detalle.hidden ? 'Ver cambios' : 'Ocultar';
    }) }, 'Ver cambios');
    return h('div', { class: 'relleno' }, h('div', { class: 'fila' },
      h('strong', {}, `v${v.numero}`), v.numero === vigente && h('span', { class: 'etiqueta fuerte' }, 'Vigente'),
      h('div', { class: 'crece' }, v.comentario ?? h('span', { class: 'suave' }, 'Sin comentario'), h('div', { class: 'suave pequeno' }, `${v.autor} · ${fecha(v.fecha)}`)),
      ver, entorno.nivel === 'Editor' && v.numero !== vigente && h('button', { onclick: () => revertir(v.numero) }, 'Volver a esta')), detalle);
  }

  function revertir(numero) {
    dialogo({
      titulo: `Volver a la versión ${numero}`, boton: `${entorno.protegido ? 'Proponer' : 'Aplicar'} en ${entorno.nombre}`,
      cuerpo: [h('p', {}, `Se publicará una versión nueva con el contenido de la v${numero}. El historial se conserva.`),
        campo('Motivo (opcional)', h('input', { name: 'comentario', maxlength: 500 }))],
      enviar: async datos => {
        const { version, propuesta } = await api('POST', `${base}/versiones/${numero}/revertir`, { versionEsperada: vigente, comentario: datos.get('comentario').trim() || null });
        avisar(propuesta ? 'Propuesta enviada. Se publicará cuando otra persona la apruebe.' : version === vigente ? 'El contenido ya era el mismo.' : `Publicada la versión ${version}.`);
        navegar();
      }
    });
  }

  agregar(versiones);
  return [lista, h('div', {}, mas)];
}

function diferencias(cambios) {
  const valor = (c, v) => c.tipo === 'Secreto' || v === null ? '••••••••' : v === '' ? '(vacío)' : c.tipo === 'Flag' && v.startsWith('{') ? resumenFlag(v) : v;
  return cambios.map(c => h('div', {}, h('span', { class: 'mono' }, c.clave), ' ', h('span', { class: 'etiqueta' }, c.cambio),
    h('div', { class: 'mono' },
      c.cambio !== 'nueva' && c.antes !== undefined && !(c.cambio === 'excluida' && c.antes === null) && h('div', { class: 'antes' }, '− ', valor(c, c.antes)),
      c.cambio !== 'quitada' && c.cambio !== 'excluida' && h('div', { class: 'despues' }, '+ ', valor(c, c.despues)))));
}

// ---------- API keys ----------

async function vistaKeys(base, entorno) {
  const [keys, lecturas] = await Promise.all([api('GET', base + '/keys'), api('GET', base + '/lecturas')]);
  const ALCANCES = { Lectura: 'Leer todo', Escritura: 'Solo publicar', Flags: 'Solo flags' };
  const limite = h('div', { hidden: true }, campo('Solo esta clave y las que cuelgan de ella (vacío: todas)', h('input', { name: 'limite', class: 'mono', maxlength: 200, placeholder: 'Web' })));
  const explicacion = h('p', { class: 'suave' });
  const alcance = h('select', { name: 'alcance', onchange: explicar }, Object.entries(ALCANCES).map(([v, t]) => h('option', { value: v }, t)));
  function explicar() {
    limite.hidden = alcance.value !== 'Escritura';
    explicacion.textContent = { Lectura: 'Lee toda la configuración de este entorno, incluidos los secretos y lo heredado de base.', Escritura: 'Publica cambios, por ejemplo desde una CI. No puede leer nada.',
      Flags: 'Pregunta por los flags con OpenFeature. No recibe valores ni secretos.' }[alcance.value];
  }
  explicar();
  const estado = k => k.revocadaEn ? 'Revocada' : k.expira && new Date(k.expira) <= new Date() ? 'Caducada' : 'Activa';
  const crear = () => dialogo({
    titulo: `Nueva API key para ${entorno.nombre}`, boton: 'Crear',
    cuerpo: [campo('Permite', alcance), explicacion, limite,
      campo('Nombre', h('input', { name: 'nombre', required: true, maxlength: 100, placeholder: 'Servidor web' })),
      campo('Caduca', h('select', { name: 'dias' }, [['365', 'En 1 año'], ['180', 'En 6 meses'], ['90', 'En 3 meses'], ['30', 'En 1 mes'], ['', 'Nunca']].map(([v, t]) => h('option', { value: v }, t))))],
    enviar: async datos => {
      const { valor } = await api('POST', base + '/keys', { nombre: datos.get('nombre'), dias: datos.get('dias') ? Number(datos.get('dias')) : null, alcance: datos.get('alcance'), limite: datos.get('alcance') === 'Escritura' ? datos.get('limite').trim() || null : null });
      await navegar();
      mostrarValorUnico('API key creada', 'Cópiala ahora: no se podrá volver a ver.', valor);
    }
  });
  const revocar = k => dialogo({
    titulo: 'Revocar API key', boton: 'Revocar', peligro: true,
    cuerpo: h('p', {}, `Las aplicaciones que usen «${k.nombre}» dejarán de tener acceso al momento.`),
    enviar: async () => { await api('DELETE', `${base}/keys/${k.id}`); await navegar(); }
  });
  return [h('div', { class: 'fila' }, h('p', { class: 'crece suave' }, 'Credenciales para las aplicaciones. Cada una sirve para un solo entorno.'), h('button', { class: 'principal', onclick: crear }, 'Nueva API key')),
    keys.length === 0 ? vacio('Este entorno no tiene API keys.')
      : tabla(['Nombre', 'Empieza por', 'Permite', 'Estado', 'Creada', 'Caduca', 'Último uso', ''], keys.map(k => h('tr', {},
        h('td', {}, k.nombre), h('td', { class: 'mono' }, k.pista + '…'), h('td', {}, ALCANCES[k.alcance], k.limite && h('div', { class: 'mono suave' }, k.limite)),
        h('td', {}, h('span', { class: estado(k) === 'Activa' ? 'etiqueta fuerte' : 'etiqueta' }, estado(k))),
        h('td', { class: 'pequeno' }, fecha(k.fechaCreado), h('div', { class: 'suave' }, k.autor)), h('td', { class: 'pequeno' }, k.expira ? fecha(k.expira) : 'Nunca'),
        h('td', { class: 'pequeno' }, fecha(k.ultimoUso)),
        h('td', { class: 'acciones' }, estado(k) === 'Activa' && h('button', { class: 'enlace peligro', onclick: () => revocar(k) }, 'Revocar'))))),
    lecturas.length > 0 && [h('h2', {}, 'Quién ha leído la configuración'), tabla(['API key', 'IP', 'Versión', 'Primera vez', 'Última vez', 'Veces'], lecturas.map(l => h('tr', {},
      h('td', {}, l.nombre), h('td', { class: 'mono' }, l.ip), h('td', {}, `v${l.version}`, !entorno.esBase && h('span', { class: 'suave' }, ` (base v${l.versionBase})`)),
      h('td', { class: 'pequeno' }, fecha(l.primera)), h('td', { class: 'pequeno' }, fecha(l.ultima)), h('td', {}, String(l.veces)))))]];
}

// ---------- Usuarios ----------

async function paginaUsuarios() {
  const [usuarios, proyectos] = await Promise.all([api('GET', '/usuarios'), api('GET', '/proyectos')]);
  pintar(h('div', { class: 'fila' }, h('h1', { class: 'crece' }, 'Usuarios'), h('button', { class: 'principal', onclick: nuevoUsuario }, 'Nuevo usuario')),
    tabla(['Usuario', 'Estado', 'Permisos', ''], usuarios.map(u => h('tr', {},
      h('td', {}, u.nombre), h('td', {}, h('span', { class: u.activo ? 'etiqueta fuerte' : 'etiqueta' }, u.activo ? 'Activo' : 'Desactivado'), u.segundoFactor && [' ', h('span', { class: 'etiqueta' }, '2FA')], u.sso && [' ', h('span', { class: 'etiqueta' }, 'SSO')]),
      h('td', {}, u.esAdmin ? 'Administrador' : u.permisos.length === 0 ? h('span', { class: 'suave' }, 'Ninguno')
        : h('div', { class: 'fila' }, u.permisos.map(p => h('span', { class: 'etiqueta' }, `${p.proyecto}/${p.entorno}: ${p.nivel.toLowerCase()}`)))),
      h('td', { class: 'acciones' }, !u.esAdmin && h('button', { class: 'enlace', onclick: () => permisos(u, proyectos) }, 'Permisos'),
        h('button', { class: 'enlace', onclick: () => editarUsuario(u) }, 'Editar'))))));
}

function nuevoUsuario() {
  dialogo({
    titulo: 'Nuevo usuario', boton: 'Crear',
    cuerpo: [campo('Nombre de usuario', h('input', { name: 'nombre', required: true, maxlength: 50, pattern: '[a-z0-9]+(-[a-z0-9]+)*', autocomplete: 'off', placeholder: 'ana-lopez' })),
      campo('Contraseña inicial (mínimo 12 caracteres)', h('input', { name: 'password', type: 'password', required: true, minlength: 12, autocomplete: 'new-password' })),
      h('label', { class: 'linea' }, h('input', { type: 'checkbox', name: 'esAdmin' }), 'Administrador: acceso a todo')],
    enviar: async datos => {
      await api('POST', '/usuarios', { nombre: datos.get('nombre'), password: datos.get('password'), esAdmin: datos.has('esAdmin') });
      await navegar();
    }
  });
}

function editarUsuario(u) {
  dialogo({
    titulo: u.nombre, boton: 'Guardar',
    cuerpo: [h('label', { class: 'linea' }, h('input', { type: 'checkbox', name: 'activo', checked: u.activo }), 'Cuenta activa'),
      h('label', { class: 'linea' }, h('input', { type: 'checkbox', name: 'esAdmin', checked: u.esAdmin }), 'Administrador: acceso a todo'),
      campo('Contraseña nueva (vacío: no cambia)', h('input', { name: 'password', type: 'password', minlength: 12, autocomplete: 'new-password' })),
      u.segundoFactor && u.nombre !== yo.nombre && h('div', {}, h('button', { type: 'button', class: 'peligro', onclick: accion(async evento => {
        const caja = evento.currentTarget.closest('dialog');
        await api('DELETE', `/usuarios/${u.id}/2fa`);
        caja.close();
        avisar('Segundo factor quitado. Sus sesiones se han cerrado.');
        await navegar();
      }) }, 'Quitar su segundo factor'))],
    enviar: async datos => {
      await api('PUT', `/usuarios/${u.id}`, { activo: datos.has('activo'), esAdmin: datos.has('esAdmin'), password: datos.get('password') || null });
      await navegar();
    }
  });
}

function permisos(u, proyectos) {
  const nivel = (p, e) => u.permisos.find(x => x.proyecto === p.clave && x.entorno === e.nombre)?.nivel ?? '';
  const selectores = [];
  dialogo({
    titulo: `Permisos de ${u.nombre}`, boton: 'Guardar',
    cuerpo: [h('p', { class: 'suave' }, 'Editar base afecta a todos los entornos del proyecto.'),
      proyectos.length === 0 && h('p', {}, 'Aún no hay proyectos.'),
      proyectos.map(p => h('fieldset', { class: 'panel' }, h('legend', {}, p.nombre), p.entornos.map(e => {
        const selector = h('select', {}, [['', 'Sin acceso'], ['Lector', 'Lector'], ['Editor', 'Editor']].map(([v, t]) => h('option', { value: v }, t)));
        selector.value = nivel(p, e);
        selectores.push({ selector, antes: selector.value, proyecto: p.clave, entorno: e.nombre });
        return campo(e.nombre, selector);
      })))],
    enviar: async () => {
      for (const s of selectores.filter(x => x.selector.value !== x.antes)) {
        await api('PUT', `/usuarios/${u.id}/permisos`, { proyecto: s.proyecto, entorno: s.entorno, nivel: s.selector.value || null });
        s.antes = s.selector.value;
      }
      await navegar();
    }
  });
}

// ---------- Auditoría ----------

async function paginaAuditoria() {
  let registros = await api('GET', '/auditoria');
  const fila = r => h('tr', {}, h('td', { class: 'pequeno' }, fecha(r.fecha)), h('td', {}, r.autor), h('td', { class: 'mono' }, r.accion), h('td', { class: 'mono' }, r.ambito ?? '—'), h('td', {}, r.detalle ?? ''), h('td', { class: 'mono' }, r.ip ?? '—'));
  const contenido = tabla(['Fecha', 'Quién', 'Acción', 'Dónde', 'Detalle', 'IP'], registros.map(fila));
  const mas = h('button', { hidden: registros.length < 100, onclick: accion(async () => {
    registros = await api('GET', '/auditoria?anterioresA=' + registros.at(-1).id);
    contenido.querySelector('tbody').append(...registros.map(fila));
    mas.hidden = registros.length < 100;
    if (registros.length === 0) registros = [{ id: 0 }];
  }) }, 'Ver anteriores');
  pintar(h('h1', {}, 'Auditoría'), contenido, h('div', {}, mas));
}

// ---------- Arranque ----------

[yo, conSso] = await Promise.all([api('GET', '/sesion').catch(() => null), api('GET', '/opciones').then(o => o.sso, () => false)]);
navegar();
