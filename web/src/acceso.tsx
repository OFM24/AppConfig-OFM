import { Acceso, Boton, Campo, Formulario } from '@ofm24/ui';
import type { SesionVisible } from './api.gen';
import { api } from './api';
import { abrirSesion, pedirAcceso, pedirCodigo } from './sesion';

type Respuesta = SesionVisible | { codigoPendiente: true };
const entrar = (respuesta: Respuesta) => ('codigoPendiente' in respuesta ? pedirCodigo() : abrirSesion(respuesta));

export const PantallaAcceso = ({ mensaje, conSso }: { mensaje: string; conSso: boolean }) => (
  <Acceso titulo="AppConfig" lema="La configuración de tus aplicaciones, en un solo sitio.">
    <Formulario
      key={mensaje}
      mensaje={mensaje}
      enviar={async datos => entrar(await api<Respuesta>('POST', '/sesion', Object.fromEntries(datos)))}
      pie={ocupado => (
        <>
          <Boton type="submit" variante="principal" disabled={ocupado}>
            Entrar
          </Boton>
          {conSso && (
            <a className="boton" href="/api/sso/entrar">
              Entrar con el SSO
            </a>
          )}
        </>
      )}
    >
      <Campo texto="Usuario">
        <input name="usuario" required autoComplete="username" autoFocus />
      </Campo>
      <Campo texto="Contraseña">
        <input name="password" type="password" required autoComplete="current-password" />
      </Campo>
    </Formulario>
  </Acceso>
);

export const PantallaCodigo = () => (
  <Acceso titulo="Segundo factor" lema="Escribe el código de tu aplicación de autenticación, o uno de recuperación.">
    <Formulario
      enviar={async datos => entrar(await api<Respuesta>('POST', '/sesion/codigo', Object.fromEntries(datos)))}
      pie={ocupado => (
        <>
          <Boton type="submit" variante="principal" disabled={ocupado}>
            Continuar
          </Boton>
          <Boton variante="enlace" onClick={() => pedirAcceso()}>
            Volver
          </Boton>
        </>
      )}
    >
      <Campo texto="Código">
        <input name="valor" required autoComplete="one-time-code" maxLength={20} className="mono" autoFocus />
      </Campo>
    </Formulario>
  </Acceso>
);
