import { Boton, Campo, Casilla, Dialogo, Tabla, useDialogo } from '@ofm24/ui';
import type { Regla, ReglasVisibles } from './api.gen';
import { api, refrescar, ruta, useLeer } from './api';
import { Nada, lineas, opcional, textoDe } from './comunes';
import type { PropsVista } from './proyecto';

const describir = (r: Regla) =>
  [
    r.obligatoria && 'Obligatoria',
    r.minimo != null && `Mínimo ${r.minimo}`,
    r.maximo != null && `Máximo ${r.maximo}`,
    r.valores && `Solo: ${r.valores.join(', ')}`,
    r.esquema && 'Esquema JSON'
  ]
    .filter(Boolean)
    .join(' · ');

export function Reglas({ proyecto }: PropsVista) {
  const destino = ruta('proyectos', proyecto.clave, 'reglas');
  const { version, reglas, problemas } = useLeer<ReglasVisibles>(destino);
  const [dialogo, abrir] = useDialogo();
  const guardar = async (nuevas: Regla[]) => {
    await api('PUT', destino, { versionEsperada: version, reglas: nuevas });
    await refrescar();
  };
  const editar = (r: Regla | null) => abrir(<EditarRegla regla={r} guardar={nueva => guardar([...reglas.filter(x => x !== r), nueva])} />);
  return (
    <>
      <div className="fila">
        <p className="crece suave">Se comprueban al publicar en cualquier entorno del proyecto.</p>
        <Boton variante="principal" onClick={() => editar(null)}>
          Nueva regla
        </Boton>
      </div>
      {problemas.length > 0 && (
        <div className="panel aviso">
          <strong>Ahora mismo no se cumple:</strong>
          <ul>
            {problemas.map((p, i) => (
              <li key={i}>
                <strong>{p.entorno}</strong>: {p.mensaje}
              </li>
            ))}
          </ul>
        </div>
      )}
      {reglas.length === 0 ? (
        <Nada>Este proyecto no tiene reglas.</Nada>
      ) : (
        <Tabla columnas={['Clave', 'Debe cumplir', '']}>
          {reglas.map(r => (
            <tr key={r.clave}>
              <td className="mono">{r.clave}</td>
              <td>{describir(r)}</td>
              <td className="acciones">
                <Boton variante="enlace" onClick={() => editar(r)}>
                  Editar
                </Boton>
                <Boton className="enlace peligro" onClick={() => guardar(reglas.filter(x => x !== r))}>
                  Quitar
                </Boton>
              </td>
            </tr>
          ))}
        </Tabla>
      )}
      {dialogo}
    </>
  );
}

function EditarRegla({ regla: r, guardar }: { regla: Regla | null; guardar: (nueva: Regla) => Promise<void> }) {
  return (
    <Dialogo
      titulo={r?.clave ?? 'Nueva regla'}
      boton="Guardar"
      enviar={async datos => {
        const numero = (nombre: string) => (datos.get(nombre) === '' ? null : Number(datos.get(nombre)));
        const valores = lineas(datos.get('valores'));
        await guardar({
          clave: r?.clave ?? textoDe(datos, 'clave'),
          obligatoria: datos.has('obligatoria'),
          minimo: numero('minimo'),
          maximo: numero('maximo'),
          valores: valores.length ? valores : null,
          esquema: opcional(datos, 'esquema')
        });
      }}
    >
      {!r && (
        <Campo texto="Clave">
          <input name="clave" className="mono" required maxLength={200} autoComplete="off" />
        </Campo>
      )}
      <Casilla texto="Obligatoria en todos los entornos" name="obligatoria" defaultChecked={r?.obligatoria ?? false} />
      <div className="fila">
        <div className="crece corto">
          <Campo texto="Mínimo">
            <input name="minimo" type="number" step="any" defaultValue={r?.minimo ?? ''} />
          </Campo>
        </div>
        <div className="crece corto">
          <Campo texto="Máximo">
            <input name="maximo" type="number" step="any" defaultValue={r?.maximo ?? ''} />
          </Campo>
        </div>
      </div>
      <Campo texto="Valores admitidos (uno por línea; vacío: cualquiera)">
        <textarea name="valores" spellCheck={false} defaultValue={r?.valores?.join('\n') ?? ''} />
      </Campo>
      <Campo texto="Esquema JSON (solo para claves JSON)">
        <textarea name="esquema" spellCheck={false} defaultValue={r?.esquema ?? ''} />
      </Campo>
    </Dialogo>
  );
}
