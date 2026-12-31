import { Boton, Dialogo, Lista, Tabla, avisar, useDialogo } from '@ofm24/ui';
import { useState, useTransition } from 'react';
import type { Comparacion, ResultadoPublicacion } from './api.gen';
import { api, refrescar, ruta, useLeer } from './api';
import { CampoMotivo, Nada, OCULTO, opcional, type Tipo } from './comunes';
import { resumenFlag } from './flags';
import type { PropsVista } from './proyecto';

export function Comparar({ base, entorno, proyecto }: PropsVista) {
  const otros = proyecto.entornos.filter(e => e !== entorno);
  const anterior = proyecto.entornos[proyecto.entornos.indexOf(entorno) - 1];
  const [de, setDe] = useState((anterior && !anterior.esBase ? anterior : otros.at(-1))?.nombre);
  const [, sinPrisa] = useTransition();
  if (!de) return <Nada>No hay otro entorno con el que comparar.</Nada>;
  return (
    <>
      <div className="fila">
        <span>Comparar {entorno.nombre} con</span>
        <div>
          <Lista
            aria-label="Comparar con"
            defaultValue={de}
            opciones={otros.map(e => [e.nombre, e.nombre] as const)}
            onChange={({ target: { value } }) => sinPrisa(() => setDe(value))}
          />
        </div>
      </div>
      <div className="bloque">
        <Tablas key={de} de={de} base={base} entorno={entorno} proyecto={proyecto} />
      </div>
    </>
  );
}

function Lado({ tipo, valor }: { tipo: Tipo | null; valor: string | null }) {
  if (tipo === null) return <span className="suave">No existe</span>;
  if (tipo === 'Secreto') return OCULTO;
  return tipo === 'Flag' && valor?.startsWith('{') ? resumenFlag(valor) : valor;
}

function Tablas({ de, base, entorno, proyecto }: PropsVista & { de: string }) {
  const entornos = new URLSearchParams({ de, a: entorno.nombre });
  const { versionDestino, diferencias } = useLeer<Comparacion>(`${ruta('proyectos', proyecto.clave, 'comparar')}?${entornos}`);
  const [elegidas, setElegidas] = useState<ReadonlySet<string>>(new Set());
  const [dialogo, abrir] = useDialogo();
  const editable = entorno.nivel === 'Editor';
  if (diferencias.length === 0) return <Nada>Las aplicaciones reciben lo mismo en los dos entornos.</Nada>;
  const claves = diferencias.filter(d => elegidas.has(d.clave)).map(d => d.clave);
  const marcar = (clave: string, si: boolean) => setElegidas(e => new Set(si ? [...e, clave] : [...e].filter(x => x !== clave)));
  const copiar = () =>
    abrir(
      <Dialogo
        titulo={`Copiar de ${de} a ${entorno.nombre}`}
        boton={entorno.protegido ? 'Proponer' : 'Publicar'}
        enviar={async datos => {
          const { version, propuesta } = await api<ResultadoPublicacion>('POST', base + '/copiar', {
            de,
            versionEsperada: versionDestino,
            claves,
            comentario: opcional(datos, 'comentario')
          });
          avisar(propuesta ? 'Propuesta enviada.' : `Publicada la versión ${version}.`);
          setElegidas(new Set());
          await refrescar();
        }}
      >
        <p>
          {entorno.nombre} quedará como {de} en: <span className="mono">{claves.join(', ')}</span>
        </p>
        <CampoMotivo />
      </Dialogo>
    );
  return (
    <>
      <Tabla columnas={[...(editable ? [''] : []), 'Clave', de, entorno.nombre]}>
        {diferencias.map(d => (
          <tr key={d.clave}>
            {editable && (
              <td>
                <input
                  type="checkbox"
                  aria-label={'Copiar ' + d.clave}
                  disabled={!d.copiable}
                  checked={elegidas.has(d.clave)}
                  onChange={e => marcar(d.clave, e.target.checked)}
                />
              </td>
            )}
            <td className="mono">{d.clave}</td>
            <td className="valor">
              <Lado tipo={d.tipoDe} valor={d.de} />
            </td>
            <td className="valor">
              <Lado tipo={d.tipoA} valor={d.a} />
            </td>
          </tr>
        ))}
      </Tabla>
      {editable && (
        <div className="fila">
          <Boton variante="principal" disabled={claves.length === 0} onClick={copiar}>
            Copiar a {entorno.nombre}
          </Boton>
        </div>
      )}
      {dialogo}
    </>
  );
}
