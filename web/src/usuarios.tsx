import { Boton, Campo, Casilla, Dialogo, Etiqueta, Lista, Tabla, avisar, useCerrar, useDialogo } from '@ofm24/ui';
import { useRef } from 'react';
import type { ProyectoVisible, UsuarioVisible } from './api.gen';
import { api, refrescar, useLeer } from './api';
import { PATRON_CLAVE } from './comunes';
import { useYo } from './sesion';

export function Usuarios() {
  const usuarios = useLeer<UsuarioVisible[]>('/usuarios'), proyectos = useLeer<ProyectoVisible[]>('/proyectos'), [dialogo, abrir] = useDialogo();
  return <>
    <div className="fila"><h1 className="crece">Usuarios</h1><Boton variante="principal" onClick={() => abrir(<NuevoUsuario />)}>Nuevo usuario</Boton></div>
    <Tabla columnas={['Usuario', 'Estado', 'Permisos', '']}>{usuarios.map(u => <tr key={u.id}>
      <td>{u.nombre}</td>
      <td><Etiqueta fuerte={u.activo}>{u.activo ? 'Activo' : 'Desactivado'}</Etiqueta>{u.segundoFactor && <> <Etiqueta>2FA</Etiqueta></>}{u.sso && <> <Etiqueta>SSO</Etiqueta></>}</td>
      <td>{u.esAdmin ? 'Administrador' : u.permisos.length === 0 ? <span className="suave">Ninguno</span>
        : <div className="fila">{u.permisos.map(p => <Etiqueta key={`${p.proyecto}/${p.entorno}`}>{`${p.proyecto}/${p.entorno}: ${p.nivel.toLowerCase()}`}</Etiqueta>)}</div>}</td>
      <td className="acciones">{!u.esAdmin && <Boton variante="enlace" onClick={() => abrir(<Permisos usuario={u} proyectos={proyectos} />)}>Permisos</Boton>}<Boton variante="enlace" onClick={() => abrir(<EditarUsuario usuario={u} />)}>Editar</Boton></td>
    </tr>)}</Tabla>
    {dialogo}
  </>;
}

const NuevoUsuario = () => <Dialogo titulo="Nuevo usuario" boton="Crear" enviar={async datos => {
  await api('POST', '/usuarios', { nombre: datos.get('nombre'), password: datos.get('password'), esAdmin: datos.has('esAdmin') });
  await refrescar();
}}>
  <Campo texto="Nombre de usuario"><input name="nombre" required maxLength={50} pattern={PATRON_CLAVE} autoComplete="off" placeholder="ana-lopez" /></Campo>
  <Campo texto="Contraseña inicial (mínimo 12 caracteres)"><input name="password" type="password" required minLength={12} autoComplete="new-password" /></Campo>
  <Casilla texto="Administrador: acceso a todo" name="esAdmin" />
</Dialogo>;

function EditarUsuario({ usuario: u }: { usuario: UsuarioVisible }) {
  const yo = useYo();
  return <Dialogo titulo={u.nombre} boton="Guardar" enviar={async datos => {
    await api('PUT', `/usuarios/${u.id}`, { activo: datos.has('activo'), esAdmin: datos.has('esAdmin'), password: datos.get('password') || null });
    await refrescar();
  }}>
    <Casilla texto="Cuenta activa" name="activo" defaultChecked={u.activo} />
    <Casilla texto="Administrador: acceso a todo" name="esAdmin" defaultChecked={u.esAdmin} />
    <Campo texto="Contraseña nueva (vacío: no cambia)"><input name="password" type="password" minLength={12} autoComplete="new-password" /></Campo>
    {u.segundoFactor && u.nombre !== yo.nombre && <QuitarSegundoFactor id={u.id} />}
  </Dialogo>;
}

function QuitarSegundoFactor({ id }: { id: string }) {
  const cerrar = useCerrar();
  return <div><Boton variante="peligro" onClick={async () => {
    await api('DELETE', `/usuarios/${id}/2fa`);
    cerrar();
    avisar('Segundo factor quitado. Sus sesiones se han cerrado.');
    await refrescar();
  }}>Quitar su segundo factor</Boton></div>;
}

function Permisos({ usuario: u, proyectos }: { usuario: UsuarioVisible; proyectos: readonly ProyectoVisible[] }) {
  // Lo ya guardado: si falla uno a mitad, al repetir solo se envían los que faltan.
  const guardados = useRef(new Map(proyectos.flatMap(p => p.entornos.map(e => [`${p.clave}/${e.nombre}`, u.permisos.find(x => x.proyecto === p.clave && x.entorno === e.nombre)?.nivel ?? ''] as [string, string]))));
  return <Dialogo titulo={`Permisos de ${u.nombre}`} boton="Guardar" enviar={async datos => {
    for (const p of proyectos) for (const e of p.entornos) {
      const clave = `${p.clave}/${e.nombre}`, nivel = String(datos.get(clave));
      if (nivel === guardados.current.get(clave)) continue;
      await api('PUT', `/usuarios/${u.id}/permisos`, { proyecto: p.clave, entorno: e.nombre, nivel: nivel || null });
      guardados.current.set(clave, nivel);
    }
    await refrescar();
  }}>
    <p className="suave">Editar base afecta a todos los entornos del proyecto.</p>
    {proyectos.length === 0 && <p>Aún no hay proyectos.</p>}
    {proyectos.map(p => <fieldset key={p.clave} className="panel"><legend>{p.nombre}</legend>{p.entornos.map(e => <Campo key={e.nombre} texto={e.nombre}>
      <Lista name={`${p.clave}/${e.nombre}`} defaultValue={u.permisos.find(x => x.proyecto === p.clave && x.entorno === e.nombre)?.nivel ?? ''} opciones={[['', 'Sin acceso'], ['Lector', 'Lector'], ['Editor', 'Editor']]} /></Campo>)}</fieldset>)}
  </Dialogo>;
}
