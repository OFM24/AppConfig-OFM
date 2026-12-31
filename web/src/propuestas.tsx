import { Boton, Etiqueta, avisar } from '@ofm24/ui';
import type { PropuestaVisible } from './api.gen';
import { api, refrescar, ruta, useLeer } from './api';
import { Comentario, Diferencias, Nada, fecha } from './comunes';
import type { PropsVista } from './proyecto';
import { useYo } from './sesion';

export function Propuestas({ base, entorno, proyecto }: PropsVista) {
  const propuestas = useLeer<PropuestaVisible[]>(base + '/propuestas');
  const { esAdmin } = useYo();
  const revisar = (p: PropuestaVisible, verbo: 'aprobar' | 'rechazar') => async () => {
    const r = await api<{ version: number } | null>('POST', `${base}/propuestas/${p.id}/${verbo}`);
    const cerrada = p.mia ? 'Propuesta retirada.' : 'Propuesta rechazada.';
    avisar(r ? `Publicada la versión ${r.version}.` : cerrada);
    await refrescar();
  };
  const proteger = async () => {
    await api('PUT', `${ruta('proyectos', proyecto.clave, 'entornos', entorno.nombre)}/proteccion`, { protegido: !entorno.protegido });
    await refrescar();
  };
  return (
    <>
      <div className="fila">
        <p className="crece suave">
          {entorno.protegido
            ? 'Los cambios de este entorno los aprueba otra persona antes de publicarse.'
            : 'Este entorno se publica sin aprobación.'}
        </p>
        {esAdmin && <Boton onClick={proteger}>{entorno.protegido ? 'Dejar de exigir aprobación' : 'Exigir aprobación'}</Boton>}
      </div>
      {propuestas.length === 0 ? (
        <Nada>No hay propuestas.</Nada>
      ) : (
        <div className="panel">
          {propuestas.map(p => (
            <div key={p.id} className="relleno bloque">
              <div className="fila">
                <Etiqueta fuerte={p.estado === 'Pendiente'}>{p.estado}</Etiqueta>
                <div className="crece">
                  <Comentario texto={p.comentario} />
                  <div className="suave pequeno">
                    {p.autor} · {fecha(p.fecha)}
                    {p.revisor && ` · ${p.estado} por ${p.revisor}, ${fecha(p.fechaRevision)}`}
                  </div>
                </div>
                {p.estado === 'Pendiente' && entorno.nivel === 'Editor' && (
                  <>
                    <Boton onClick={revisar(p, 'rechazar')}>{p.mia ? 'Retirar' : 'Rechazar'}</Boton>
                    {!p.mia && (
                      <Boton variante="principal" onClick={revisar(p, 'aprobar')}>
                        Aprobar y publicar
                      </Boton>
                    )}
                  </>
                )}
              </div>
              {p.cambios && <Diferencias cambios={p.cambios} />}
            </div>
          ))}
        </div>
      )}
    </>
  );
}
