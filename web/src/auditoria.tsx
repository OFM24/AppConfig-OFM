import { Boton, Tabla } from '@ofm24/ui';
import { useSuspenseInfiniteQuery } from '@tanstack/react-query';
import type { RegistroAuditoria } from './api.gen';
import { api } from './api';
import { fecha } from './comunes';

const PAGINA = 100;

export function Auditoria() {
  const {
    data: { pages },
    hasNextPage,
    fetchNextPage
  } = useSuspenseInfiniteQuery({
    queryKey: ['/auditoria'],
    initialPageParam: null as number | null,
    queryFn: ({ pageParam }) => api<RegistroAuditoria[]>('GET', '/auditoria' + (pageParam === null ? '' : `?anterioresA=${pageParam}`)),
    getNextPageParam: ultima => (ultima.length < PAGINA ? null : ultima.at(-1)!.id!)
  });
  return (
    <>
      <h1>Auditoría</h1>
      <Tabla movil="compacta" columnas={['Fecha', 'Quién', 'Acción', 'Dónde', 'Detalle', 'IP']}>
        {pages.flat().map(r => (
          <tr key={r.id}>
            <td className="pequeno">{fecha(r.fecha)}</td>
            <td>{r.autor}</td>
            <td className="mono">{r.accion}</td>
            <td className="mono">{r.ambito ?? '—'}</td>
            <td>{r.detalle ?? ''}</td>
            <td className="mono">{r.ip ?? '—'}</td>
          </tr>
        ))}
      </Tabla>
      <div>
        {hasNextPage && (
          <Boton
            onClick={async () => {
              const r = await fetchNextPage();
              if (r.error) throw r.error;
            }}
          >
            Ver anteriores
          </Boton>
        )}
      </div>
    </>
  );
}
