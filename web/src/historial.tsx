import { Boton, Dialogo, Etiqueta, avisar, useDialogo } from '@ofm24/ui';
import { useSuspenseInfiniteQuery } from '@tanstack/react-query';
import { useState } from 'react';
import type { DiferenciaVisible, ResultadoPublicacion, ResumenVersion, VersionVisible } from './api.gen';
import { api, refrescar } from './api';
import { CampoMotivo, Comentario, Diferencias, Nada, fecha, opcional } from './comunes';
import type { PropsVista } from './proyecto';

const PAGINA = 50;

function resultado(propuesta: string | null | undefined, version: number, vigente: number) {
  if (propuesta) return 'Propuesta enviada. Se publicará cuando otra persona la apruebe.';
  return version === vigente ? 'El contenido ya era el mismo.' : `Publicada la versión ${version}.`;
}

export function Historial({ base, entorno }: PropsVista) {
  const {
    data: { pages },
    hasNextPage,
    fetchNextPage
  } = useSuspenseInfiniteQuery({
    queryKey: [base + '/versiones'],
    initialPageParam: null as number | null,
    queryFn: ({ pageParam }) => api<ResumenVersion[]>('GET', base + '/versiones' + (pageParam === null ? '' : `?anterioresA=${pageParam}`)),
    getNextPageParam: ultima => (ultima.length < PAGINA ? null : ultima.at(-1)!.numero)
  });
  const [dialogo, abrir] = useDialogo();
  const versiones = pages.flat();
  const vigente = versiones[0]?.numero;
  if (vigente === undefined) return <Nada>Todavía no se ha publicado nada en este entorno.</Nada>;
  const revertir = (numero: number) =>
    abrir(
      <Dialogo
        titulo={`Volver a la versión ${numero}`}
        boton={`${entorno.protegido ? 'Proponer' : 'Aplicar'} en ${entorno.nombre}`}
        enviar={async datos => {
          const { version, propuesta } = await api<ResultadoPublicacion>('POST', `${base}/versiones/${numero}/revertir`, {
            versionEsperada: vigente,
            comentario: opcional(datos, 'comentario')
          });
          avisar(resultado(propuesta, version, vigente));
          void refrescar();
        }}
      >
        <p>Se publicará una versión nueva con el contenido de la v{numero}. El historial se conserva.</p>
        <CampoMotivo />
      </Dialogo>
    );
  return (
    <>
      <div className="panel">
        {versiones.map(v => (
          <Version
            key={v.numero}
            base={base}
            version={v}
            vigente={v.numero === vigente}
            revertir={entorno.nivel === 'Editor' ? revertir : undefined}
          />
        ))}
      </div>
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
      {dialogo}
    </>
  );
}

function Version({
  base,
  version: v,
  vigente,
  revertir
}: {
  base: string;
  version: ResumenVersion;
  vigente: boolean;
  revertir: ((numero: number) => void) | undefined;
}) {
  const [cambios, setCambios] = useState<readonly DiferenciaVisible[] | null>(null);
  const [abierta, setAbierta] = useState(false);
  const alternar = async () => {
    if (!cambios) setCambios((await api<VersionVisible>('GET', `${base}/versiones/${v.numero}`)).cambios);
    setAbierta(!abierta);
  };
  return (
    <div className="relleno">
      <div className="fila">
        <strong>v{v.numero}</strong>
        {vigente && <Etiqueta fuerte>Vigente</Etiqueta>}
        <div className="crece">
          <Comentario texto={v.comentario} />
          <div className="suave pequeno">
            {v.autor} · {fecha(v.fecha)}
          </div>
        </div>
        <Boton variante="enlace" aria-expanded={abierta} onClick={alternar}>
          {abierta ? 'Ocultar' : 'Ver cambios'}
        </Boton>
        {revertir && !vigente && <Boton onClick={() => revertir(v.numero)}>Volver a esta</Boton>}
      </div>
      {abierta && cambios && <Diferencias cambios={cambios} />}
    </div>
  );
}
