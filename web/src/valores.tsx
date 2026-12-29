import { Boton, Campo, Dialogo, ErrorApi, Etiqueta, Lista, Tabla, avisar, clases, useDialogo } from '@ofm24/ui';
import { useRef, useState } from 'react';
import type { ConfiguracionVisible, EntradaVisible, ResultadoPublicacion } from './api.gen';
import { api, consultas, refrescar, useLeer } from './api';
import { Nada, OCULTO, TIPOS, ValorUnico, textoDe, type Tipo } from './comunes';
import { ControlFlag, leerFlag, resumenFlag } from './flags';
import { apuntar, comprobarClave, comprobarValor, filas, id, sinCambio, type CambioPendiente, type Fila, type Pendientes } from './pendientes';
import type { PropsVista } from './proyecto';
import { descartarSinPublicar, useAvisoAlSalir } from './sinPublicar';

export function Valores({ base, entorno }: PropsVista) {
  const actual = useLeer<ConfiguracionVisible>(base + '/config'), editable = entorno.nivel === 'Editor';
  const [pendientes, setPendientes] = useState<Pendientes>(new Map()), [buscado, setBuscado] = useState(''), [dialogo, abrir] = useDialogo();
  const comentario = useRef<HTMLInputElement>(null);
  useAvisoAlSalir(pendientes.size > 0);

  const cambiar = (cambio: CambioPendiente) => setPendientes(p => apuntar(p, actual.entradas, cambio));
  const editar = (visible: Editable | null, entrada?: EntradaVisible) => abrir(<EditarClave visible={visible} entrada={entrada} existe={clave => pendientes.has(id(clave)) || actual.entradas.some(e => id(e.clave) === id(clave))} alAceptar={cambiar} />);

  async function publicar() {
    try {
      const { version, propuesta } = await api<ResultadoPublicacion>('POST', base + '/versiones', { versionEsperada: actual.version, comentario: comentario.current?.value.trim() || null, cambios: [...pendientes.values()] });
      avisar(propuesta ? 'Propuesta enviada. Se publicará cuando otra persona la apruebe.' : `Publicada la versión ${version}.`);
    } catch (error) {
      if (!(error instanceof ErrorApi) || error.estado !== 409) throw error;
      // Alguien se ha adelantado: se recargan los valores y se conservan los cambios para revisarlos.
      await consultas.refetchQueries({ queryKey: [base + '/config'] }, { throwOnError: true });
      throw new Error('Alguien ha publicado antes que tú. Se han cargado sus valores y se conservan tus cambios: revísalos y publica de nuevo.');
    }
    descartarSinPublicar(); // Ya están enviados: salir mientras se recarga no pierde nada.
    await refrescar();
    setPendientes(new Map());
  }

  const visibles = filas(actual.entradas, pendientes, buscado);
  return <>
    <div className="fila">
      <div className="crece"><input type="search" placeholder="Buscar clave…" aria-label="Buscar clave" value={buscado} onChange={e => setBuscado(e.target.value)} /></div>
      <Etiqueta fuerte>{actual.version === 0 ? 'Sin publicar' : `Versión ${actual.version}`}</Etiqueta>
      {editable ? <Boton variante="principal" onClick={() => editar(null)}>Añadir clave</Boton> : <Etiqueta>Solo lectura</Etiqueta>}
    </div>
    <div>{visibles.length === 0 ? <Nada>{buscado ? 'Ninguna clave coincide.' : editable ? 'Aún no hay claves. Añade la primera.' : 'Aún no hay claves.'}</Nada>
      : <Tabla columnas={['Clave', 'Tipo', 'Valor', 'Origen', '']}>{visibles.map(f => <FilaClave key={id((f.cambio ?? f.entrada)!.clave)} fila={f} esBase={entorno.esBase} editable={editable} cambiar={cambiar} editar={editar}
        deshacer={clave => setPendientes(p => sinCambio(p, clave))}
        revelar={async clave => { const { valor } = await api<{ valor: string }>('POST', base + '/secretos/revelar', { clave }); abrir(<ValorUnico titulo={clave} texto="La consulta ha quedado registrada en la auditoría." valor={valor} />); }} />)}</Tabla>}</div>
    {pendientes.size > 0 && <div className="barra"><div className="fila">
      <strong>{pendientes.size === 1 ? '1 cambio' : `${pendientes.size} cambios`}</strong>
      <input ref={comentario} className="crece" maxLength={500} placeholder="Qué cambia y por qué (opcional)" aria-label="Comentario" />
      <Boton onClick={() => setPendientes(new Map())}>Descartar</Boton>
      <Boton variante="principal" onClick={publicar}>{actual.protegido ? 'Proponer' : 'Publicar'} en {entorno.nombre}</Boton>
    </div></div>}
    {dialogo}
  </>;
}

interface Editable { clave: string; tipo: Tipo; valor?: string | null }
interface PropsFila {
  fila: Fila; esBase: boolean; editable: boolean;
  cambiar: (cambio: CambioPendiente) => void; editar: (visible: Editable, entrada?: EntradaVisible) => void; deshacer: (clave: string) => void; revelar: (clave: string) => Promise<void>;
}

function FilaClave({ fila: { entrada, cambio }, esBase, editable, cambiar, editar, deshacer, revelar }: PropsFila) {
  if (entrada?.tipo === 'Excluida' && !cambio) return <tr className="quitada"><td className="mono clave">{entrada.clave}</td>
    <td>{entrada.tipoBase && <Etiqueta>{TIPOS[entrada.tipoBase]}</Etiqueta>}</td><td className="valor suave">La aplicación no la recibe</td><td><Etiqueta fuerte>Excluida</Etiqueta></td>
    <td className="acciones">{editable && <Boton variante="enlace" onClick={() => cambiar({ clave: entrada.clave, tipo: 'Excluida', quitar: true })}>Volver a heredar</Boton>}</td></tr>;

  const quitada = cambio?.quitar || cambio?.excluir;
  const visible = (cambio && !quitada ? cambio : entrada) as Editable;
  const heredada = entrada?.heredada && !cambio, sobrescribe = !esBase && (entrada?.sobrescribe || (entrada?.heredada && cambio));
  const origen = cambio?.excluir ? 'Se excluirá' : quitada ? (entrada?.tipo === 'Excluida' || entrada?.sobrescribe ? 'Volverá a heredar' : 'Se quitará')
    : cambio ? 'Sin publicar' : heredada ? 'Heredado de base' : sobrescribe ? 'Sobrescribe base' : 'Propio';
  const { clave, tipo } = visible;
  return <tr className={clases(cambio && 'pendiente', quitada && 'quitada')}>
    <td className="mono clave">{clave}</td>
    <td><Etiqueta>{TIPOS[tipo] ?? TIPOS[entrada?.tipoBase ?? ''] ?? '—'}</Etiqueta></td>
    <td className="valor">{tipo !== 'Excluida' && <Valor clave={clave} tipo={tipo} valor={visible.valor ?? ''} editable={editable} cambiar={cambiar} />}</td>
    <td><Etiqueta fuerte={!heredada}>{origen}</Etiqueta></td>
    <td className="acciones">{editable && <>
      {cambio && <Boton variante="enlace" onClick={() => deshacer(clave)}>Deshacer</Boton>}
      {!cambio && !heredada && tipo === 'Secreto' && <Boton variante="enlace" onClick={() => revelar(clave)}>Ver</Boton>}
      {!quitada && <Boton variante="enlace" onClick={() => editar(visible, entrada)}>{heredada ? 'Sobrescribir' : 'Editar'}</Boton>}
      {!cambio && !heredada && <Boton className="enlace peligro" onClick={() => cambiar({ clave, tipo, quitar: true })}>{entrada?.sobrescribe ? 'Heredar' : 'Quitar'}</Boton>}
      {!cambio && heredada && !esBase && <Boton className="enlace peligro" onClick={() => cambiar({ clave, tipo, excluir: true })}>Excluir</Boton>}
    </>}</td></tr>;
}

function Valor({ clave, tipo, valor, editable, cambiar }: { clave: string; tipo: Tipo; valor: string; editable: boolean; cambiar: PropsFila['cambiar'] }) {
  if (tipo === 'Secreto') return OCULTO;
  if (tipo === 'Flag' && valor.startsWith('{')) return resumenFlag(valor);
  if (tipo !== 'Flag') return valor === '' ? <span className="suave">(vacío)</span> : valor;
  return <input type="checkbox" className="interruptor" role="switch" aria-label={clave} checked={valor === 'true'} disabled={!editable} onChange={e => cambiar({ clave, tipo, valor: String(e.target.checked) })} />;
}

function EditarClave({ visible, entrada, existe, alAceptar }: { visible: Editable | null; entrada?: EntradaVisible | undefined; existe: (clave: string) => boolean; alAceptar: (cambio: CambioPendiente) => void }) {
  const [tipo, setTipo] = useState<Tipo>(visible?.tipo ?? 'Texto'), [inicial, setInicial] = useState(visible && visible.tipo !== 'Secreto' ? visible.valor ?? '' : '');
  const tipoFijo = !!entrada && (entrada.heredada || entrada.sobrescribe); // El tipo lo fija la base cuando la clave existe allí.
  function aceptar(datos: FormData) {
    const clave = visible?.clave ?? textoDe(datos, 'clave');
    comprobarClave(clave);
    if (!visible && existe(clave)) throw new Error('Esa clave ya existe.');
    alAceptar({ clave, tipo, valor: tipo === 'Flag' ? leerFlag(datos) : comprobarValor(tipo, String(datos.get('valor'))) });
  }
  return <Dialogo titulo={visible?.clave ?? 'Nueva clave'} boton="Aceptar" enviar={aceptar}>
    {!visible && <Campo texto="Clave"><input name="clave" className="mono" required maxLength={200} autoComplete="off" placeholder="Smtp:Host" /></Campo>}
    <Campo texto="Tipo"><Lista name="tipo" disabled={tipoFijo} value={tipo} opciones={TIPOS} onChange={e => { setTipo(e.target.value as Tipo); setInicial(''); }} /></Campo>
    {(tipo === 'Texto' || tipo === 'Secreto') && <p className="suave pequeno">{'Puedes usar otra clave escribiendo ${Clave}. Para escribirlo tal cual: $${Clave}.'}</p>}
    {tipoFijo && <p className="suave pequeno">El tipo es el mismo que en base.</p>}
    <div key={tipo}><Campo texto="Valor">{tipo === 'Flag' ? <ControlFlag valor={inicial} />
      : tipo === 'Secreto' ? <input name="valor" type="password" autoComplete="new-password" required placeholder={visible ? 'Escribe el valor nuevo' : ''} />
        : tipo === 'Numero' ? <input name="valor" inputMode="decimal" required defaultValue={inicial} /> : <textarea name="valor" defaultValue={inicial} spellCheck={false} />}</Campo></div>
  </Dialogo>;
}
