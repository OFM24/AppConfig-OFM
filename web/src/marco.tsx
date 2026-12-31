import { Avisos, Boton, Icono, avisar, mensajeDe, unir } from '@ofm24/ui';
import { useSuspenseQuery } from '@tanstack/react-query';
import { Component, Suspense, useEffect, type ReactNode } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router';
import type { AvisosVisibles } from './api.gen';
import { PantallaAcceso, PantallaCodigo } from './acceso';
import { api, consultas, ruta } from './api';
import { Nada } from './comunes';
import { ConYo, leerSesion, pedirAcceso, pedirCodigo, useSesion, useYo } from './sesion';
import { descartarSinPublicar, puedeSalir } from './sinPublicar';

const MENSAJES: Record<string, string> = {
  'sso-error': 'No se ha podido entrar con el SSO. Prueba otra vez o usa tu contraseña.',
  'sso-sin-cuenta': 'Tu usuario del SSO no puede entrar aquí. Si ya tienes cuenta, entra con tu contraseña y vincúlalo en «Mi cuenta».',
  'sso-ocupado': 'Ese usuario del SSO ya está vinculado a otra cuenta.'
};

export function Raiz({ conSso }: { conSso: boolean }) {
  const { yo, pantalla, mensaje } = useSesion();
  const { pathname } = useLocation();
  const navegar = useNavigate();
  useEffect(() => {
    const vuelta = /^\/acceso(?:\/([^/]*))?/.exec(pathname);
    if (!vuelta) return;
    // Vuelta del SSO. Se limpia la dirección para que recargar no repita el mensaje.
    void navegar('/', { replace: true });
    const motivo = vuelta[1] ?? '';
    if (motivo === 'codigo') pedirCodigo();
    else if (leerSesion().yo) avisar(MENSAJES[motivo] ?? MENSAJES['sso-error']!, true);
    else pedirAcceso(MENSAJES[motivo] ?? '');
  }, [pathname, navegar]);
  useEffect(() => {
    if (!yo) consultas.clear();
  }, [yo]); // Quien entre después no ve lo del anterior.
  const entrada = pantalla === 'codigo' ? <PantallaCodigo /> : <PantallaAcceso mensaje={mensaje} conSso={conSso} />;
  return (
    <>
      {yo ? (
        <ConYo value={yo}>
          <Marco />
        </ConYo>
      ) : (
        entrada
      )}
      <Avisos />
    </>
  );
}

function Marco() {
  const yo = useYo();
  const { pathname } = useLocation();
  const seccion = pathname.split('/')[1] || 'proyectos';
  const enlace = (destino: string, texto: string) => (
    <Link to={'/' + destino} aria-current={seccion === destino ? 'page' : undefined}>
      {texto}
    </Link>
  );
  const salir = async () => {
    if (!puedeSalir()) return;
    await api('DELETE', '/sesion');
    descartarSinPublicar();
    pedirAcceso();
  };
  return (
    <>
      <header className="cabecera">
        <Link className="marca" to="/proyectos">
          <img src="/icono.svg" alt="" />
          AppConfig
        </Link>
        <nav aria-label="Principal">
          {enlace('proyectos', 'Proyectos')}
          {yo.esAdmin && enlace('usuarios', 'Usuarios')}
          {yo.esAdmin && enlace('auditoria', 'Auditoría')}
        </nav>
        {enlace('cuenta', yo.nombre)}
        <Boton variante="enlace" onClick={salir}>
          <Icono nombre="salir" />
          Salir
        </Boton>
      </header>
      {/* Al cambiar de página se sigue viendo la anterior hasta que llegan los datos: el enrutador navega como transición. */}
      <Suspense fallback={<main aria-busy="true" />}>
        <main key={pathname} className="entra">
          <SiFalla>
            <AvisosPendientes pagina={pathname} />
            <Outlet />
          </SiFalla>
        </main>
      </Suspense>
    </>
  );
}

/** Lo que falla al cargar se cuenta en la página. Las consultas fallidas se olvidan para que volver a entrar las repita. */
class SiFalla extends Component<{ children: ReactNode }, { error: unknown }> {
  override state = { error: null as unknown };
  static getDerivedStateFromError = (error: unknown) => ({ error });
  override componentWillUnmount() {
    consultas.removeQueries({ predicate: q => q.state.status === 'error' });
  }
  override render() {
    return this.state.error ? <Nada>{mensajeDe(this.state.error)}</Nada> : this.props.children;
  }
}

function AvisosPendientes({ pagina }: { pagina: string }) {
  const yo = useYo();
  const {
    data: { keys, propuestas }
  } = useSuspenseQuery({ queryKey: ['/avisos', pagina], queryFn: () => api<AvisosVisibles>('GET', '/avisos') });
  const dias = (expira: string) => {
    const d = Math.max(0, Math.ceil((Date.parse(expira) - Date.now()) / 864e5));
    return d === 1 ? ' en 1 día' : ` en ${d} días`;
  };
  return (
    <>
      {propuestas.map(p => (
        <div key={`${p.proyecto}/${p.entorno}`} className="panel aviso">
          {p.pendientes === 1 ? 'Hay 1 propuesta por revisar en ' : `Hay ${p.pendientes} propuestas por revisar en `}
          <Link to={ruta('proyectos', p.proyecto, p.entorno, 'propuestas')}>
            {p.proyecto}/{p.entorno}
          </Link>
        </div>
      ))}
      {keys.length > 0 && (
        <div className="panel aviso">
          API keys que caducan pronto:{' '}
          {unir(
            keys.slice(0, 5).map(k => (
              <>
                <Link to={ruta('proyectos', k.proyecto, k.entorno, 'keys')}>
                  {k.nombre} ({k.proyecto}/{k.entorno})
                </Link>
                {dias(k.expira)}
              </>
            ))
          )}
          {keys.length > 5 && ` y ${keys.length - 5} más`}
        </div>
      )}
      {yo.esAdmin && !yo.segundoFactor && (
        <div className="panel aviso">
          Tu cuenta de administrador no tiene segundo factor. <Link to="/cuenta">Actívalo</Link>
        </div>
      )}
    </>
  );
}
