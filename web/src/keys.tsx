import { Boton, Campo, Dialogo, Etiqueta, Lista, Tabla, useDialogo } from '@ofm24/ui';
import { useState, type ReactNode } from 'react';
import type { Alcance, KeyVisible, Lectura } from './api.gen';
import { api, refrescar, useLeer } from './api';
import { Nada, ValorUnico, fecha, opcional } from './comunes';
import type { PropsVista } from './proyecto';

const ALCANCES: Record<Alcance, string> = { Lectura: 'Leer todo', Escritura: 'Solo publicar', Flags: 'Solo flags' };
const EXPLICACIONES: Record<Alcance, string> = {
  Lectura: 'Lee toda la configuración de este entorno, incluidos los secretos y lo heredado de base.',
  Escritura: 'Publica cambios, por ejemplo desde una CI. No puede leer nada.',
  Flags: 'Pregunta por los flags con OpenFeature. No recibe valores ni secretos.'
};
function estado(k: KeyVisible) {
  if (k.revocadaEn) return 'Revocada';
  return k.expira && new Date(k.expira) <= new Date() ? 'Caducada' : 'Activa';
}

export function Keys({ base, entorno }: PropsVista) {
  const keys = useLeer<KeyVisible[]>(base + '/keys');
  const lecturas = useLeer<Lectura[]>(base + '/lecturas');
  const [dialogo, abrir] = useDialogo();
  const revocar = (k: KeyVisible) =>
    abrir(
      <Dialogo
        titulo="Revocar API key"
        boton="Revocar"
        peligro
        enviar={async () => {
          await api('DELETE', `${base}/keys/${k.id}`);
          await refrescar();
        }}
      >
        <p>Las aplicaciones que usen «{k.nombre}» dejarán de tener acceso al momento.</p>
      </Dialogo>
    );
  return (
    <>
      <div className="fila">
        <p className="crece suave">Credenciales para las aplicaciones. Cada una sirve para un solo entorno.</p>
        <Boton variante="principal" onClick={() => abrir(<NuevaKey base={base} entorno={entorno.nombre} abrir={abrir} />)}>
          Nueva API key
        </Boton>
      </div>
      {keys.length === 0 ? (
        <Nada>Este entorno no tiene API keys.</Nada>
      ) : (
        <Tabla columnas={['Nombre', 'Empieza por', 'Permite', 'Estado', 'Creada', 'Caduca', 'Último uso', '']}>
          {keys.map(k => (
            <tr key={k.id}>
              <td>{k.nombre}</td>
              <td className="mono">{k.pista}…</td>
              <td>
                {ALCANCES[k.alcance]}
                {k.limite && <div className="mono suave">{k.limite}</div>}
              </td>
              <td>
                <Etiqueta fuerte={estado(k) === 'Activa'}>{estado(k)}</Etiqueta>
              </td>
              <td className="pequeno">
                {fecha(k.fechaCreado)}
                <div className="suave">{k.autor}</div>
              </td>
              <td className="pequeno">{k.expira ? fecha(k.expira) : 'Nunca'}</td>
              <td className="pequeno">{fecha(k.ultimoUso)}</td>
              <td className="acciones">
                {estado(k) === 'Activa' && (
                  <Boton className="enlace peligro" onClick={() => revocar(k)}>
                    Revocar
                  </Boton>
                )}
              </td>
            </tr>
          ))}
        </Tabla>
      )}
      {lecturas.length > 0 && (
        <>
          <h2>Quién ha leído la configuración</h2>
          <Tabla columnas={['API key', 'IP', 'Versión', 'Primera vez', 'Última vez', 'Veces']}>
            {lecturas.map((l, i) => (
              <tr key={i}>
                <td>{l.nombre}</td>
                <td className="mono">{l.ip}</td>
                <td>
                  v{l.version}
                  {!entorno.esBase && <span className="suave"> (base v{l.versionBase})</span>}
                </td>
                <td className="pequeno">{fecha(l.primera)}</td>
                <td className="pequeno">{fecha(l.ultima)}</td>
                <td>{l.veces}</td>
              </tr>
            ))}
          </Tabla>
        </>
      )}
      {dialogo}
    </>
  );
}

function NuevaKey({ base, entorno, abrir }: { base: string; entorno: string; abrir: (nodo: ReactNode) => void }) {
  const [alcance, setAlcance] = useState<Alcance>('Lectura');
  return (
    <Dialogo
      titulo={`Nueva API key para ${entorno}`}
      boton="Crear"
      enviar={async datos => {
        const dias = datos.get('dias');
        const { valor } = await api<{ valor: string }>('POST', base + '/keys', {
          nombre: datos.get('nombre'),
          dias: dias ? Number(dias) : null,
          alcance,
          limite: alcance === 'Escritura' ? opcional(datos, 'limite') : null
        });
        await refrescar();
        abrir(<ValorUnico titulo="API key creada" texto="Cópiala ahora: no se podrá volver a ver." valor={valor} />);
      }}
    >
      <Campo texto="Permite">
        <Lista name="alcance" value={alcance} opciones={ALCANCES} onChange={e => setAlcance(e.target.value as Alcance)} />
      </Campo>
      <p className="suave">{EXPLICACIONES[alcance]}</p>
      <div hidden={alcance !== 'Escritura'}>
        <Campo texto="Solo esta clave y las que cuelgan de ella (vacío: todas)">
          <input name="limite" className="mono" maxLength={200} placeholder="Web" />
        </Campo>
      </div>
      <Campo texto="Nombre">
        <input name="nombre" required maxLength={100} placeholder="Servidor web" />
      </Campo>
      <Campo texto="Caduca">
        <Lista
          name="dias"
          opciones={[
            ['365', 'En 1 año'],
            ['180', 'En 6 meses'],
            ['90', 'En 3 meses'],
            ['30', 'En 1 mes'],
            ['', 'Nunca']
          ]}
        />
      </Campo>
    </Dialogo>
  );
}
