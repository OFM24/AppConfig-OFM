import { Boton, Campo, Dialogo, Etiqueta, useDialogo } from '@ofm24/ui';
import { Link } from 'react-router';
import type { ProyectoVisible } from './api.gen';
import { api, refrescar, ruta, useLeer } from './api';
import { Nada, PATRON_CLAVE, useIr } from './comunes';
import { useYo } from './sesion';

export function Proyectos() {
  const proyectos = useLeer<ProyectoVisible[]>('/proyectos');
  const { esAdmin } = useYo();
  const [dialogo, abrir] = useDialogo();
  return (
    <>
      <div className="fila">
        <h1 className="crece titular">Proyectos</h1>
        {esAdmin && (
          <Boton variante="principal" onClick={() => abrir(<NuevoProyecto />)}>
            Nuevo proyecto
          </Boton>
        )}
      </div>
      {proyectos.length === 0 ? (
        <Nada>
          {esAdmin
            ? 'Aún no hay proyectos. Crea el primero para empezar.'
            : 'No tienes acceso a ningún proyecto. Pídeselo a un administrador.'}
        </Nada>
      ) : (
        <div className="proyectos sin-fondo">
          {proyectos.map(p => (
            <Link key={p.clave} className="panel" to={ruta('proyectos', p.clave)}>
              <div>
                <h2>{p.nombre}</h2>
                <span className="mono suave">{p.clave}</span>
              </div>
              <div className="fila">
                {p.entornos.map(e => (
                  <Etiqueta key={e.nombre}>{e.nombre}</Etiqueta>
                ))}
              </div>
            </Link>
          ))}
        </div>
      )}
      {dialogo}
    </>
  );
}

function NuevoProyecto() {
  const ir = useIr();
  return (
    <Dialogo
      titulo="Nuevo proyecto"
      boton="Crear"
      enviar={async datos => {
        const creado = await api<ProyectoVisible>('POST', '/proyectos', Object.fromEntries(datos));
        await refrescar(); // La página del proyecto lo busca en esta lista.
        ir(ruta('proyectos', creado.clave));
      }}
    >
      <Campo texto="Nombre">
        <input name="nombre" required maxLength={100} />
      </Campo>
      <Campo texto="Clave (para las URL; no se puede cambiar)">
        <input name="clave" required maxLength={50} pattern={PATRON_CLAVE} placeholder="mi-app" />
      </Campo>
      <p className="suave pequeno">Se crea con los entornos base, dev, staging y prod.</p>
    </Dialogo>
  );
}
