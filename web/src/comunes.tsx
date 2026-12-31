import { Boton, Campo, Dialogo, Icono, Vacio, avisar } from '@ofm24/ui';
import type { ReactNode } from 'react';
import { useNavigate } from 'react-router';
import type { DiferenciaVisible, TipoEntrada } from './api.gen';
import { resumenFlag } from './flags';

export type Tipo = NonNullable<TipoEntrada>;
export const TIPOS: Record<string, string> = { Texto: 'Texto', Numero: 'Número', Json: 'JSON', Flag: 'Feature flag', Secreto: 'Secreto' };
export const OCULTO = '••••••••';
export const PATRON_CLAVE = '[a-z0-9]+(-[a-z0-9]+)*';

export const fecha = (texto: string | null | undefined) =>
  texto ? new Date(texto).toLocaleString('es', { dateStyle: 'medium', timeStyle: 'short' }) : '—';
export const lineas = (texto: FormDataEntryValue | null) =>
  String(texto ?? '')
    .split('\n')
    .map(l => l.trim())
    .filter(Boolean);
export const textoDe = (datos: FormData, nombre: string) => String(datos.get(nombre) ?? '').trim();
/** Vacío: null. */
export const opcional = (datos: FormData, nombre: string) => textoDe(datos, nombre) || null;

export const Nada = ({ children }: { children: ReactNode }) => (
  <Vacio>
    <p>{children}</p>
  </Vacio>
);
export const Comentario = ({ texto }: { texto: string | null }) => texto ?? <span className="suave">Sin comentario</span>;
export const CampoMotivo = () => (
  <Campo texto="Motivo (opcional)">
    <input name="comentario" maxLength={500} />
  </Campo>
);

/** Un valor que solo se enseña una vez, listo para copiar. */
export const ValorUnico = ({ titulo, texto, valor }: { titulo: string; texto: string; valor: string }) => (
  <Dialogo titulo={titulo} cerrarTexto="Cerrar">
    <p className="suave">{texto}</p>
    <textarea readOnly aria-label={titulo} defaultValue={valor} />
    <div>
      <Boton
        onClick={async () => {
          await navigator.clipboard.writeText(valor);
          avisar('Copiado.');
        }}
      >
        <Icono nombre="copiar" />
        Copiar
      </Boton>
    </div>
  </Dialogo>
);

function verValor(tipo: DiferenciaVisible['tipo'], valor: string | null) {
  if (tipo === 'Secreto' || valor === null) return OCULTO;
  if (valor === '') return '(vacío)';
  return tipo === 'Flag' && valor.startsWith('{') ? resumenFlag(valor) : valor;
}

/** Lo que cambia en una versión o en una propuesta. */
export const Diferencias = ({ cambios }: { cambios: readonly DiferenciaVisible[] }) => {
  return (
    <div className="diferencias">
      {cambios.map(c => (
        <div key={c.clave}>
          <span className="mono">{c.clave}</span> <span className="etiqueta">{c.cambio}</span>
          <div className="mono">
            {c.cambio !== 'nueva' && c.antes !== undefined && !(c.cambio === 'excluida' && c.antes === null) && (
              <div className="antes">− {verValor(c.tipo, c.antes)}</div>
            )}
            {c.cambio !== 'quitada' && c.cambio !== 'excluida' && <div className="despues">+ {verValor(c.tipo, c.despues)}</div>}
          </div>
        </div>
      ))}
    </div>
  );
};

export const useIr = () => {
  const navegar = useNavigate();
  return (destino: string) => {
    void navegar(destino);
  };
};
