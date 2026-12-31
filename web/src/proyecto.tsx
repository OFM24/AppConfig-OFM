import { Boton, Campo, Dialogo, Icono, Lista, Menu, useDialogo, useMovil } from '@ofm24/ui';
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
export interface PropsVista {
  base: string;
  entorno: EntornoVisible;
  proyecto: ProyectoVisible;
}
const VISTAS: Record<string, ComponentType<PropsVista>> = {
  valores: Valores,
  historial: Historial,
  propuestas: Propuestas,
  comparar: Comparar,
  keys: Keys,
  reglas: Reglas
};

/** Las pestañas que ve cada persona, en orden. */
function vistasDe(proyecto: ProyectoVisible, esAdmin: boolean) {
  const vistas: [vista: string, texto: string][] = [
    ['valores', 'Valores'],
    ['historial', 'Historial'],
    ['propuestas', 'Propuestas']
  ];
  if (proyecto.entornos.length > 1) vistas.push(['comparar', 'Comparar']);
  if (esAdmin) vistas.push(['keys', 'API keys'], ['reglas', 'Reglas del proyecto']);
  return vistas;
}

export function Proyecto() {
  const { clave = '', entorno: pedido, vista = 'valores' } = useParams();
  const { esAdmin } = useYo();
  const [dialogo, abrir] = useDialogo();
  const movil = useMovil();
  const ir = useIr();
  const proyecto = useLeer<ProyectoVisible[]>('/proyectos').find(p => p.clave === clave);
  if (!proyecto) throw new Error('El proyecto no existe o no tienes acceso.');
  const entorno = proyecto.entornos.find(e => e.nombre === pedido) ?? proyecto.entornos[0]!;
  const Vista = VISTAS[vista] ?? Valores;
  const vistas = vistasDe(proyecto, esAdmin);
  const destino = (v: string) => ruta('proyectos', clave, entorno.nombre, v);
  const herencia = (
    <span className="suave">{entorno.esBase ? 'Los demás entornos heredan estos valores.' : 'Hereda de base lo que no defina aquí.'}</span>
  );
  const anadirEntorno = () => abrir(<NuevoEntorno clave={clave} />);
  const borrar = () => abrir(<BorrarProyecto clave={clave} />);
  return (
    <>
      <div className="fila">
        <div className="crece">
          <h1>{proyecto.nombre}</h1>
          <span className="mono suave">{clave}</span>
        </div>
        {esAdmin && movil && (
          <Menu
            etiqueta="Más acciones del proyecto"
            opciones={[
              { texto: 'Añadir entorno', icono: 'mas', alPulsar: anadirEntorno },
              { texto: 'Borrar proyecto', icono: 'borrar', peligro: true, alPulsar: borrar }
            ]}
          />
        )}
        {esAdmin && !movil && (
          <>
            <Boton onClick={anadirEntorno}>Añadir entorno</Boton>
            <Boton variante="peligro" onClick={borrar}>
              Borrar proyecto
            </Boton>
          </>
        )}
      </div>
      <nav className="pestanas" aria-label="Entornos">
        {proyecto.entornos.map(e => (
          <Link
            key={e.nombre}
            to={ruta('proyectos', clave, e.nombre, vista)}
            aria-current={e === entorno ? 'page' : undefined}
            title={e.protegido ? 'Otra persona aprueba los cambios' : undefined}
          >
            {e.nombre}
            {e.protegido && (
              <>
                {' '}
                <Icono nombre="candado" titulo="Protegido" />
              </>
            )}
          </Link>
        ))}
      </nav>
      {/* En el móvil las seis pestañas ocuparían dos líneas: van en un desplegable. */}
      {movil ? (
        <div className="bloque">
          <Campo texto="Ver">
            <Lista
              value={vistas.some(([v]) => v === vista) ? vista : 'valores'}
              opciones={vistas}
              onChange={e => ir(destino(e.target.value))}
            />
          </Campo>
          <p className="pequeno">{herencia}</p>
        </div>
      ) : (
        <nav className="fila pequeno" aria-label="Vistas">
          {vistas.map(([v, texto]) => (
            <Link key={v} to={destino(v)} aria-current={v === vista ? 'page' : undefined}>
              {texto}
            </Link>
          ))}
          {herencia}
        </nav>
      )}
      <Vista base={ruta('proyectos', clave, 'entornos', entorno.nombre)} entorno={entorno} proyecto={proyecto} />
      {dialogo}
    </>
  );
}

function NuevoEntorno({ clave }: { clave: string }) {
  const ir = useIr();
  return (
    <Dialogo
      titulo="Añadir entorno"
      boton="Añadir"
      enviar={async datos => {
        await api('POST', ruta('proyectos', clave, 'entornos'), Object.fromEntries(datos));
        await refrescar();
        ir(ruta('proyectos', clave, textoDe(datos, 'nombre')));
      }}
    >
      <Campo texto="Nombre">
        <input name="nombre" required maxLength={50} pattern={PATRON_CLAVE} placeholder="qa" />
      </Campo>
    </Dialogo>
  );
}

function BorrarProyecto({ clave }: { clave: string }) {
  const ir = useIr();
  return (
    <Dialogo
      titulo="Borrar proyecto"
      boton="Borrar para siempre"
      peligro
      enviar={async datos => {
        await api('DELETE', `${ruta('proyectos', clave)}?confirmar=${encodeURIComponent(String(datos.get('confirmar')))}`);
        descartarSinPublicar();
        ir('/proyectos');
        void refrescar();
      }}
    >
      <p>
        Se borran todos sus valores, su historial y sus API keys. Las aplicaciones que lo usen dejarán de recibir configuración. No se puede
        deshacer.
      </p>
      <Campo texto={`Escribe ${clave} para confirmar`}>
        <input name="confirmar" required autoComplete="off" />
      </Campo>
    </Dialogo>
  );
}
