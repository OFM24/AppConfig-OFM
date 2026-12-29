import { Boton, Campo, Dialogo, Icono, useDialogo } from '@ofm24/ui';
import type { ComponentType } from 'react';
import { Link, useParams } from 'react-router';
import type { EntornoVisible, ProyectoVisible } from './api.gen';
import { api, refrescar, ruta, useLeer } from './api';
import { Comparar } from './comparar';
import { PATRON_CLAVE, textoDe, useIr } from './comunes';
import { Historial } from './historial';
import { Keys } from './keys';
import { Propuestas } from './propuestas';
import { Reglas } from './reglas';
import { useYo } from './sesion';
import { descartarSinPublicar } from './sinPublicar';
import { Valores } from './valores';

/** `base` es la ruta del entorno en la API. */
export interface PropsVista { base: string; entorno: EntornoVisible; proyecto: ProyectoVisible }
const VISTAS: Record<string, ComponentType<PropsVista>> = { valores: Valores, historial: Historial, propuestas: Propuestas, comparar: Comparar, keys: Keys, reglas: Reglas };

export function Proyecto() {
  const { clave = '', entorno: pedido, vista = 'valores' } = useParams(), { esAdmin } = useYo(), [dialogo, abrir] = useDialogo();
  const proyecto = useLeer<ProyectoVisible[]>('/proyectos').find(p => p.clave === clave);
  if (!proyecto) throw new Error('El proyecto no existe o no tienes acceso.');
  const entorno = proyecto.entornos.find(e => e.nombre === pedido) ?? proyecto.entornos[0]!, Vista = VISTAS[vista] ?? Valores;
  const pestana = (v: string, texto: string) => <Link to={ruta('proyectos', clave, entorno.nombre, v)} aria-current={v === vista ? 'page' : undefined}>{texto}</Link>;
  return <>
    <div className="fila">
      <div className="crece"><h1>{proyecto.nombre}</h1><span className="mono suave">{clave}</span></div>
      {esAdmin && <><Boton onClick={() => abrir(<NuevoEntorno clave={clave} />)}>Añadir entorno</Boton><Boton variante="peligro" onClick={() => abrir(<BorrarProyecto clave={clave} />)}>Borrar proyecto</Boton></>}
    </div>
    <nav className="pestanas" aria-label="Entornos">{proyecto.entornos.map(e => <Link key={e.nombre} to={ruta('proyectos', clave, e.nombre, vista)} aria-current={e === entorno ? 'page' : undefined} title={e.protegido ? 'Otra persona aprueba los cambios' : undefined}>
      {e.nombre}{e.protegido && <> <Icono nombre="candado" titulo="Protegido" /></>}</Link>)}</nav>
    <nav className="fila pequeno" aria-label="Vistas">
      {pestana('valores', 'Valores')}{pestana('historial', 'Historial')}{pestana('propuestas', 'Propuestas')}{proyecto.entornos.length > 1 && pestana('comparar', 'Comparar')}
      {esAdmin && pestana('keys', 'API keys')}{esAdmin && pestana('reglas', 'Reglas del proyecto')}
      <span className="suave">{entorno.esBase ? 'Los demás entornos heredan estos valores.' : 'Hereda de base lo que no defina aquí.'}</span>
    </nav>
    <Vista base={ruta('proyectos', clave, 'entornos', entorno.nombre)} entorno={entorno} proyecto={proyecto} />
    {dialogo}
  </>;
}

function NuevoEntorno({ clave }: { clave: string }) {
  const ir = useIr();
  return <Dialogo titulo="Añadir entorno" boton="Añadir" enviar={async datos => {
    await api('POST', ruta('proyectos', clave, 'entornos'), Object.fromEntries(datos));
    await refrescar();
    ir(ruta('proyectos', clave, textoDe(datos, 'nombre')));
  }}>
    <Campo texto="Nombre"><input name="nombre" required maxLength={50} pattern={PATRON_CLAVE} placeholder="qa" /></Campo>
  </Dialogo>;
}

function BorrarProyecto({ clave }: { clave: string }) {
  const ir = useIr();
  return <Dialogo titulo="Borrar proyecto" boton="Borrar para siempre" peligro enviar={async datos => {
    await api('DELETE', `${ruta('proyectos', clave)}?confirmar=${encodeURIComponent(String(datos.get('confirmar')))}`);
    descartarSinPublicar();
    ir('/proyectos');
    void refrescar();
  }}>
    <p>Se borran todos sus valores, su historial y sus API keys. Las aplicaciones que lo usen dejarán de recibir configuración. No se puede deshacer.</p>
    <Campo texto={`Escribe ${clave} para confirmar`}><input name="confirmar" required autoComplete="off" /></Campo>
  </Dialogo>;
}
