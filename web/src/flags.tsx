// Un flag es true, false o un segmento: porcentaje de usuarios, lista de usuarios y reglas por atributo.
import { Campo, Lista } from '@ofm24/ui';
import { useState } from 'react';

interface Segmentos {
  porcentaje?: number;
  usuarios?: string[];
  reglas?: { atributo: string; valores: string[] }[];
}

export function resumenFlag(valor: string) {
  const { porcentaje = 0, usuarios = [], reglas = [] } = JSON.parse(valor) as Segmentos;
  return [
    `${porcentaje} %`,
    usuarios.length > 0 && `${usuarios.length} ${usuarios.length === 1 ? 'usuario' : 'usuarios'}`,
    ...reglas.map(r => `${r.atributo} = ${r.valores.join(', ')}`)
  ]
    .filter(Boolean)
    .join(' · ');
}

export function ControlFlag({ valor }: { valor: string }) {
  const s = valor.startsWith('{') ? (JSON.parse(valor) as Segmentos) : null;
  const [modo, setModo] = useState(s ? 'segmentos' : valor || 'true');
  return (
    <div className="bloque">
      <Lista
        name="modo"
        value={modo}
        onChange={e => setModo(e.target.value)}
        opciones={[
          ['true', 'Activado'],
          ['false', 'Desactivado'],
          ['segmentos', 'Solo para algunos']
        ]}
      />
      <div className="bloque" hidden={modo !== 'segmentos'}>
        <Campo texto="Porcentaje de usuarios">
          <input name="porcentaje" type="number" min={0} max={100} step={0.01} defaultValue={s?.porcentaje ?? 0} />
        </Campo>
        <Campo texto="Siempre para estos usuarios (uno por línea)">
          <textarea name="usuarios" spellCheck={false} defaultValue={s?.usuarios?.join('\n') ?? ''} />
        </Campo>
        <Campo texto="Siempre si cumple (una regla por línea: atributo=valor1,valor2)">
          <textarea
            name="reglas"
            spellCheck={false}
            placeholder="plan=pro,empresa"
            defaultValue={s?.reglas?.map(r => `${r.atributo}=${r.valores.join(',')}`).join('\n') ?? ''}
          />
        </Campo>
        <p className="suave pequeno">
          Solo lo distinguen las aplicaciones que evalúan los flags con OpenFeature. Las demás lo reciben desactivado.
        </p>
      </div>
    </div>
  );
}

export function leerFlag(datos: FormData) {
  if (datos.get('modo') !== 'segmentos') return String(datos.get('modo'));
  const lineas = (nombre: string) =>
    String(datos.get(nombre) ?? '')
      .split('\n')
      .map(l => l.trim())
      .filter(Boolean);
  const reglas = lineas('reglas').map(linea => {
    const [atributo = '', ...resto] = linea.split('=');
    const valores = resto
      .join('=')
      .split(',')
      .map(v => v.trim())
      .filter(Boolean);
    if (!atributo.trim() || valores.length === 0) throw new Error(`La regla «${linea}» debe ser atributo=valor1,valor2.`);
    return { atributo: atributo.trim(), valores };
  });
  return JSON.stringify({ porcentaje: Number(datos.get('porcentaje') || 0), usuarios: lineas('usuarios'), reglas });
}
