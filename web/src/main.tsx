import { createRoot } from 'react-dom/client';
import type { SesionVisible } from './api.gen';
import { App, crearRutas } from './App';
import { api } from './api';
import './estilos.css';
import { abrirSesion } from './sesion';

const [yo, conSso] = await Promise.all([
  api<SesionVisible>('GET', '/sesion').catch(() => null),
  api<{ sso: boolean }>('GET', '/opciones').then(
    o => o.sso,
    () => false
  )
]);
if (yo) abrirSesion(yo);
createRoot(document.getElementById('app')!).render(<App rutas={crearRutas(conSso)} />);
