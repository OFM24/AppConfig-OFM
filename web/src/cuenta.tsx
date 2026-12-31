import { Boton, Campo, Dialogo, Etiqueta, useDialogo } from '@ofm24/ui';
import { useEffect, type ReactNode } from 'react';
import type { SesionVisible } from './api.gen';
import { api, refrescar, useLeer } from './api';
import { ValorUnico } from './comunes';
import { abrirSesion, pedirAcceso } from './sesion';

const Bloque = ({ titulo, estado, texto, children }: { titulo: string; estado?: string | false; texto: string; children: ReactNode }) => (
  <div className="panel relleno bloque">
    <div className="fila">
      <h2 className="crece">{titulo}</h2>
      {estado && <Etiqueta fuerte>{estado}</Etiqueta>}
    </div>
    <p className="suave">{texto}</p>
    <div className="fila">{children}</div>
  </div>
);

export const CampoCodigo = ({ texto = 'Código de 6 dígitos' }: { texto?: string }) => (
  <Campo texto={texto}>
    <input name="valor" required autoComplete="one-time-code" maxLength={20} className="mono" />
  </Campo>
);

export function Cuenta({ conSso }: { conSso: boolean }) {
  const yo = useLeer<SesionVisible>('/sesion');
  const [dialogo, abrir] = useDialogo();
  useEffect(() => abrirSesion(yo), [yo]); // El resto del panel se entera de lo que cambia aquí.
  const activar = async () =>
    abrir(<ActivarSegundoFactor {...await api<{ secreto: string; qr: string[] }>('POST', '/cuenta/2fa')} abrir={abrir} />);
  const quitar = () =>
    abrir(
      <Dialogo
        titulo="Quitar segundo factor"
        boton="Quitar"
        peligro
        enviar={async datos => {
          await api('POST', '/cuenta/2fa/quitar', { valor: datos.get('valor') });
          await refrescar();
        }}
      >
        <CampoCodigo texto="Código actual o de recuperación" />
      </Dialogo>
    );
  return (
    <>
      <h1>Mi cuenta</h1>
      <Bloque
        titulo="Segundo factor"
        estado={yo.segundoFactor && 'Activo'}
        texto="Además de la contraseña, un código de tu aplicación de autenticación."
      >
        {yo.segundoFactor ? (
          <Boton variante="peligro" onClick={quitar}>
            Quitar
          </Boton>
        ) : (
          <Boton variante="principal" onClick={activar}>
            Activar
          </Boton>
        )}
      </Bloque>
      {(conSso || yo.sso) && (
        <Bloque titulo="SSO" estado={yo.sso && 'Vinculado'} texto="Entra con tu usuario del SSO, sin la contraseña de aquí.">
          {yo.sso ? (
            yo.conPassword && (
              <Boton
                onClick={async () => {
                  await api('DELETE', '/cuenta/sso');
                  await refrescar();
                }}
              >
                Desvincular
              </Boton>
            )
          ) : (
            <a className="boton" href="/api/sso/vincular">
              Vincular
            </a>
          )}
        </Bloque>
      )}
      {yo.conPassword && (
        <Bloque titulo="Contraseña" texto="Al cambiarla se cierran todas tus sesiones.">
          <Boton onClick={() => abrir(<CambiarPassword />)}>Cambiar</Boton>
        </Bloque>
      )}
      {dialogo}
    </>
  );
}

/** Dibuja el código a partir de filas de unos y ceros. */
const CodigoQr = ({ filas }: { filas: readonly string[] }) => (
  <svg
    className="qr"
    role="img"
    aria-label="Código QR para la aplicación de autenticación"
    viewBox={`0 0 ${filas[0]?.length ?? 0} ${filas.length}`}
  >
    <path d={filas.flatMap((fila, y) => [...fila].map((c, x) => (c === '1' ? `M${x} ${y}h1v1h-1z` : ''))).join('')} />
  </svg>
);

function ActivarSegundoFactor({ secreto, qr, abrir }: { secreto: string; qr: string[]; abrir: (nodo: ReactNode) => void }) {
  return (
    <Dialogo
      titulo="Activar segundo factor"
      boton="Activar"
      enviar={async datos => {
        const { recuperacion } = await api<{ recuperacion: string[] }>('POST', '/cuenta/2fa/activar', { valor: datos.get('valor') });
        await refrescar();
        abrir(
          <ValorUnico
            titulo="Códigos de recuperación"
            texto="Guárdalos: cada uno sirve una vez para entrar si pierdes el móvil. No se volverán a mostrar."
            valor={recuperacion.join('\n')}
          />
        );
      }}
    >
      <p>Escanea el código con tu aplicación de autenticación y escribe el número que muestre.</p>
      <CodigoQr filas={qr} />
      <p className="suave pequeno">
        Si no puedes escanearlo, escribe esta clave: <span className="mono">{secreto.match(/.{1,4}/g)?.join(' ')}</span>
      </p>
      <CampoCodigo />
    </Dialogo>
  );
}

const CambiarPassword = () => (
  <Dialogo
    titulo="Cambiar contraseña"
    boton="Cambiar"
    enviar={async datos => {
      await api('POST', '/sesion/password', Object.fromEntries(datos));
      pedirAcceso('Contraseña cambiada. Entra con la nueva.');
    }}
  >
    <p className="suave">Se cerrarán todas tus sesiones.</p>
    <Campo texto="Contraseña actual">
      <input type="password" name="actual" required autoComplete="current-password" />
    </Campo>
    <Campo texto="Contraseña nueva (mínimo 12 caracteres)">
      <input type="password" name="nueva" required minLength={12} autoComplete="new-password" />
    </Campo>
  </Dialogo>
);
