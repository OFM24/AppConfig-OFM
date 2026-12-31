import { Boton, Campo, Dialogo, ErrorApi, Etiqueta, Lista, Tabla, avisar, clases, useDialogo } from '@ofm24/ui';
import { useRef, useState } from 'react';
import type { ConfiguracionVisible, EntradaVisible, ResultadoPublicacion } from './api.gen';
import { api, consultas, refrescar, useLeer } from './api';
import { Nada, OCULTO, TIPOS, ValorUnico, textoDe, type Tipo } from './comunes';
import { ControlFlag, leerFlag, resumenFlag } from './flags';
import {
  apuntar,
  comprobarClave,
  comprobarValor,
  estadoFila,
  filas,
  id,
  sinCambio,
  type Accion,
  type CambioPendiente,
  type Fila,
  type Pendientes
} from './pendientes';
import type { PropsVista } from './proyecto';
import { descartarSinPublicar, useAvisoAlSalir } from './sinPublicar';

export function Valores({ base, entorno }: PropsVista) {
  const actual = useLeer<ConfiguracionVisible>(base + '/config');
  const editable = entorno.nivel === 'Editor';
  const [pendientes, setPendientes] = useState<Pendientes>(new Map());
  const [buscado, setBuscado] = useState('');
  const [dialogo, abrir] = useDialogo();
  const comentario = useRef<HTMLInputElement>(null);
  useAvisoAlSalir(pendientes.size > 0);

  const cambiar = (cambio: CambioPendiente) => setPendientes(p => apuntar(p, actual.entradas, cambio));
  const existe = (clave: string) => pendientes.has(id(clave)) || actual.entradas.some(e => id(e.clave) === id(clave));
  const editar = (visible: Editable | null, entrada?: EntradaVisible) =>
    abrir(<EditarClave visible={visible} entrada={entrada} existe={existe} alAceptar={cambiar} />);
  const deshacer = (clave: string) => setPendientes(p => sinCambio(p, clave));
  const revelar = async (clave: string) => {
    const { valor } = await api<{ valor: string }>('POST', base + '/secretos/revelar', { clave });
    abrir(<ValorUnico titulo={clave} texto="La consulta ha quedado registrada en la auditoría." valor={valor} />);
  };

  async function publicar() {
    try {
      const { version, propuesta } = await api<ResultadoPublicacion>('POST', base + '/versiones', {
        versionEsperada: actual.version,
        comentario: comentario.current?.value.trim() || null,
        cambios: [...pendientes.values()]
      });
      avisar(propuesta ? 'Propuesta enviada. Se publicará cuando otra persona la apruebe.' : `Publicada la versión ${version}.`);
    } catch (error) {
      if (!(error instanceof ErrorApi) || error.estado !== 409) throw error;
      // Alguien se ha adelantado: se recargan los valores y se conservan los cambios para revisarlos.
      await consultas.refetchQueries({ queryKey: [base + '/config'] }, { throwOnError: true });
      throw new Error(
        'Alguien ha publicado antes que tú. Se han cargado sus valores y se conservan tus cambios: revísalos y publica de nuevo.'
      );
    }
    descartarSinPublicar(); // Ya están enviados: salir mientras se recarga no pierde nada.
    await refrescar();
    setPendientes(new Map());
  }

  const visibles = filas(actual.entradas, pendientes, buscado);
  return (
    <>
      <div className="fila">
        <div className="crece">
          <input
            type="search"
            placeholder="Buscar clave…"
            aria-label="Buscar clave"
            value={buscado}
            onChange={e => setBuscado(e.target.value)}
          />
        </div>
        <Etiqueta fuerte>{actual.version === 0 ? 'Sin publicar' : `Versión ${actual.version}`}</Etiqueta>
        {editable ? (
          <Boton variante="principal" onClick={() => editar(null)}>
            Añadir clave
          </Boton>
        ) : (
          <Etiqueta>Solo lectura</Etiqueta>
        )}
      </div>
      <div>
        {visibles.length === 0 ? (
          <Nada>{motivoVacio(buscado, editable)}</Nada>
        ) : (
          <Tabla columnas={['Clave', 'Tipo', 'Valor', 'Origen', '']}>
            {visibles.map(f => (
              <FilaClave
                key={id((f.cambio ?? f.entrada)!.clave)}
                fila={f}
                esBase={entorno.esBase}
                editable={editable}
                cambiar={cambiar}
                editar={editar}
                deshacer={deshacer}
                revelar={revelar}
              />
            ))}
          </Tabla>
        )}
      </div>
      {pendientes.size > 0 && (
        <div className="barra">
          <div className="fila">
            <strong>{pendientes.size === 1 ? '1 cambio' : `${pendientes.size} cambios`}</strong>
            <input
              ref={comentario}
              className="crece"
              maxLength={500}
              placeholder="Qué cambia y por qué (opcional)"
              aria-label="Comentario"
            />
            <Boton onClick={() => setPendientes(new Map())}>Descartar</Boton>
            <Boton variante="principal" onClick={publicar}>
              {actual.protegido ? 'Proponer' : 'Publicar'} en {entorno.nombre}
            </Boton>
          </div>
        </div>
      )}
      {dialogo}
    </>
  );
}

function motivoVacio(buscado: string, editable: boolean) {
  if (buscado) return 'Ninguna clave coincide.';
  return editable ? 'Aún no hay claves. Añade la primera.' : 'Aún no hay claves.';
}

interface Editable {
  clave: string;
  tipo: Tipo;
  valor?: string | null;
}
interface PropsFila {
  fila: Fila;
  esBase: boolean;
  editable: boolean;
  cambiar: (cambio: CambioPendiente) => void;
  editar: (visible: Editable, entrada?: EntradaVisible) => void;
  deshacer: (clave: string) => void;
  revelar: (clave: string) => Promise<void>;
}

const TEXTOS: Record<Accion, string> = {
  deshacer: 'Deshacer',
  ver: 'Ver',
  editar: 'Editar',
  sobrescribir: 'Sobrescribir',
  quitar: 'Quitar',
  heredar: 'Heredar',
  'volver-a-heredar': 'Volver a heredar',
  excluir: 'Excluir'
};
const PELIGROSAS: readonly Accion[] = ['quitar', 'heredar', 'excluir'];

function FilaClave({ fila, esBase, editable, cambiar, editar, deshacer, revelar }: PropsFila) {
  const { entrada } = fila;
  const { clave, tipo, valor, origen, pendiente, quitada, heredada, acciones } = estadoFila(fila, esBase);
  const excluida = !pendiente && quitada;
  const tipoVisible = TIPOS[tipo] ?? TIPOS[entrada?.tipoBase ?? ''];
  const hacer: Record<Accion, () => void | Promise<void>> = {
    deshacer: () => deshacer(clave),
    ver: () => revelar(clave),
    editar: () => editar({ clave, tipo, valor }, entrada),
    sobrescribir: () => editar({ clave, tipo, valor }, entrada),
    quitar: () => cambiar({ clave, tipo, quitar: true }),
    heredar: () => cambiar({ clave, tipo, quitar: true }),
    'volver-a-heredar': () => cambiar({ clave, tipo, quitar: true }),
    excluir: () => cambiar({ clave, tipo, excluir: true })
  };
  return (
    <tr className={clases(pendiente && 'pendiente', quitada && 'quitada')}>
      <td className="mono clave">{clave}</td>
      <td>{(tipoVisible || !excluida) && <Etiqueta>{tipoVisible ?? '—'}</Etiqueta>}</td>
      {excluida ? (
        <td className="valor suave">La aplicación no la recibe</td>
      ) : (
        <td className="valor">
          {tipo !== 'Excluida' && <Valor clave={clave} tipo={tipo} valor={valor} editable={editable} cambiar={cambiar} />}
        </td>
      )}
      <td>
        <Etiqueta fuerte={!heredada}>{origen}</Etiqueta>
      </td>
      <td className="acciones">
        {editable &&
          acciones.map(a =>
            PELIGROSAS.includes(a) ? (
              <Boton key={a} className="enlace peligro" onClick={hacer[a]}>
                {TEXTOS[a]}
              </Boton>
            ) : (
              <Boton key={a} variante="enlace" onClick={hacer[a]}>
                {TEXTOS[a]}
              </Boton>
            )
          )}
      </td>
    </tr>
  );
}

function Valor({
  clave,
  tipo,
  valor,
  editable,
  cambiar
}: {
  clave: string;
  tipo: Tipo;
  valor: string;
  editable: boolean;
  cambiar: PropsFila['cambiar'];
}) {
  if (tipo === 'Secreto') return OCULTO;
  if (tipo === 'Flag' && valor.startsWith('{')) return resumenFlag(valor);
  if (tipo !== 'Flag') return valor === '' ? <span className="suave">(vacío)</span> : valor;
  return (
    <input
      type="checkbox"
      className="interruptor"
      role="switch"
      aria-label={clave}
      checked={valor === 'true'}
      disabled={!editable}
      onChange={e => cambiar({ clave, tipo, valor: String(e.target.checked) })}
    />
  );
}

/** El campo que corresponde a cada tipo. */
function CampoValor({ tipo, inicial, nueva }: { tipo: Tipo; inicial: string; nueva: boolean }) {
  switch (tipo) {
    case 'Flag':
      return <ControlFlag valor={inicial} />;
    case 'Secreto':
      return (
        <input name="valor" type="password" autoComplete="new-password" required placeholder={nueva ? '' : 'Escribe el valor nuevo'} />
      );
    case 'Numero':
      return <input name="valor" inputMode="decimal" required defaultValue={inicial} />;
    default:
      return <textarea name="valor" defaultValue={inicial} spellCheck={false} />;
  }
}

interface PropsEditar {
  visible: Editable | null;
  entrada?: EntradaVisible | undefined;
  existe: (clave: string) => boolean;
  alAceptar: (cambio: CambioPendiente) => void;
}

function EditarClave({ visible, entrada, existe, alAceptar }: PropsEditar) {
  const [tipo, setTipo] = useState<Tipo>(visible?.tipo ?? 'Texto');
  const [inicial, setInicial] = useState(visible && visible.tipo !== 'Secreto' ? (visible.valor ?? '') : '');
  const tipoFijo = !!entrada && (entrada.heredada || entrada.sobrescribe); // El tipo lo fija la base cuando la clave existe allí.
  function aceptar(datos: FormData) {
    const clave = visible?.clave ?? textoDe(datos, 'clave');
    comprobarClave(clave);
    if (!visible && existe(clave)) throw new Error('Esa clave ya existe.');
    alAceptar({ clave, tipo, valor: tipo === 'Flag' ? leerFlag(datos) : comprobarValor(tipo, String(datos.get('valor'))) });
  }
  return (
    <Dialogo titulo={visible?.clave ?? 'Nueva clave'} boton="Aceptar" enviar={aceptar}>
      {!visible && (
        <Campo texto="Clave">
          <input name="clave" className="mono" required maxLength={200} autoComplete="off" placeholder="Smtp:Host" />
        </Campo>
      )}
      <Campo texto="Tipo">
        <Lista
          name="tipo"
          disabled={tipoFijo}
          value={tipo}
          opciones={TIPOS}
          onChange={e => {
            setTipo(e.target.value as Tipo);
            setInicial('');
          }}
        />
      </Campo>
      {(tipo === 'Texto' || tipo === 'Secreto') && (
        <p className="suave pequeno">{'Puedes usar otra clave escribiendo ${Clave}. Para escribirlo tal cual: $${Clave}.'}</p>
      )}
      {tipoFijo && <p className="suave pequeno">El tipo es el mismo que en base.</p>}
      <div key={tipo}>
        <Campo texto="Valor">
          <CampoValor tipo={tipo} inicial={inicial} nueva={!visible} />
        </Campo>
      </div>
    </Dialogo>
  );
}
