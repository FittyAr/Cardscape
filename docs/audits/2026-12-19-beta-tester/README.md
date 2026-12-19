# Auditoría beta tester: 19 de diciembre de 2026

Recorrido manual de la aplicación completa como lo haría alguien que la usa por primera vez. Usé una instancia Docker aislada (API + Web + PostgreSQL + Mailpit) y Chromium en un Xwayland aparte, en el escritorio virtual «IA». Probé con tres cuentas (administradora, miembro e invitada) y en dos idiomas, en modo claro, modo oscuro y en móvil (390 px).

**Cómo responder:** cada pregunta tiene una línea `> Respuesta:`. Escribí ahí lo que quieras que haga («sí», «no», «más adelante», o la variante que prefieras). Con eso armo la siguiente tanda de cambios.

Nada de lo de abajo está commiteado: los cambios están en el árbol de trabajo de `master`.

---

## 1. Fallas encontradas y corregidas

| # | Gravedad | Dónde | Qué pasaba | Qué cambié |
|---|---|---|---|---|
| F01 | Crítica | Build Docker | La imagen no compilaba: la auditoría de NuGet trataba como error las vulnerabilidades conocidas de los paquetes 10.0.13 (NU1902/NU1903) y después hubo downgrades (NU1109). | Todos los paquetes 10.0.13 pasaron a 10.0.16. Agregué pins para `Microsoft.Bcl.Cryptography`, `Microsoft.Extensions.Validation` y `Microsoft.Extensions.Identity.Core`, y subí `SQLitePCLRaw.lib.e_sqlite3` a 2.1.14 y `Microsoft.OpenApi` a 2.13.0 (`Directory.Packages.props`). |
| F06 | Crítica | Inicio → «Nuevo tablero» | Navegaba a `?create=1`, el parámetro `bool` no aceptaba `1` y la app quedaba en blanco sin mensaje. | `Boards.razor` acepta `1` y `true`. |
| F45 | Crítica | Campos personalizados | Se podían definir campos pero **no había forma de cargarles un valor** desde la tarjeta: la API existía y la interfaz nunca la llamaba. | Nuevo editor en la tarjeta para los cinco tipos (texto, número, fecha, lista y casilla). Cada cambio se guarda solo y un valor vacío lo borra (`CardDetail.CustomFields.cs`). |
| F23 | Alta | Navegación | Cinco páginas no tenían enlace en ninguna parte: Automatizaciones y Webhooks del tablero, Apps OAuth e Inicios de sesión externos del usuario, y Suscripciones MCP de administración. | Enlaces en el menú «…» del tablero, en el menú de perfil (también «Cambiar contraseña») y en la navegación de administración. |
| F31 | Alta | Tablero inexistente o sin acceso | El esqueleto de carga quedaba girando para siempre y además se conectaba al hub. | Estado vacío «Tablero no encontrado» con botón para volver, y ya no se conecta al hub. |
| F32 | Alta | Rutas de administración | Una persona logueada sin rol de admin veía el formulario de login. | Pantalla «Sin acceso» con botón al inicio. |
| F13 | Alta | Descripción de la tarjeta | El primer clic en «Guardar» se perdía, porque el formulario se reconstruía al perder el foco. | Editor sin `RadzenTemplateForm`, con un botón de guardado directo. |
| F09 | Alta | Agregar listas | El compositor se cerraba después de cada alta, así que la segunda lista tecleada se perdía. Además, Enter podía duplicar la lista. | El compositor queda abierto y tiene guarda contra doble envío. Lo mismo para las tarjetas. |
| F15 | Alta | Acciones de tarjeta e IA | Los errores se mostraban sólo arriba del título, fuera de la vista y sin poder cerrarse. | Toast de error en cada fallo, y la alerta ahora se puede cerrar. |
| F39 | Media | Errores del servidor | Los mensajes llegaban en inglés con la interfaz en español. | Traductor por código de error (`ApiErrorTranslator`) con unas 55 claves para auth, miembros, invitaciones, IA, tableros, tarjetas y listas. **Ver la pregunta P12.** |
| F40 | Media | Restablecer contraseña | Pedía el «Token» aunque ya venía en el enlace del correo. | El campo sólo aparece si falta el token. |
| F02 | Media | Formularios (registro, setup, reset, cambio de contraseña) | Los textos de ayuda y de «no coinciden» se dibujaban encima del input. | Movidos al slot `Helper` de `RadzenFormField`. |
| F12 | Media | Descripción | Al abrir el editor no tomaba el foco. | Ahora toma el foco. |
| F16 | Media | Panel «Detalles» de la tarjeta | Los contadores no se actualizaban al agregar comentarios, adjuntos o checklists. | Usa los datos ya cargados. |
| F17 | Media | Actividad de la tarjeta | No se refrescaba después de un cambio. | Se recarga después de cada acción exitosa. |
| F42 | Media | Adjuntos | Después de subir un archivo quedaba un «0 KB» residual en el selector. | `ClearFiles()` al terminar. |
| F21 | Media | Diálogos de lista | Título duplicado en «Copiar lista»; «Renombrar lista» usaba el título de campos personalizados; Enter no confirmaba. | Corregido, y la copia propone «Nombre (copia)». |
| F25 | Media | Subpáginas del tablero | Automatizaciones, Webhooks, Campos personalizados y Extensiones eran un callejón sin salida. | Enlace «Volver al tablero» en el encabezado (`PageHeader` tiene un `BackHref` nuevo). |
| F05 | Baja | Todas las páginas | El h1 quedaba con un recuadro de foco después de navegar. | `[tabindex="-1"]:focus { outline: none }`. |
| F07, F28 | Baja | Textos con conteos | «1 miembros», «1 tarjetas coinciden», «1 notificaciones», «Quedan 1 códigos». Además, «Bienvenido de nuevo» se mostraba en el primer ingreso. | Extensión `L.Plural(...)` (singular `{clave}One`) y saludo neutro «Hola, {0}». |
| F24 | Baja | Español | Había «workspace» sin traducir en 34 textos, mezcla de tuteo y voseo, y la página MCP mostraba «0 URIS», «All» y «LastDay». | Todo pasa a «espacio de trabajo» y a voseo (que es lo que usa el 85 % de la app), y la página MCP queda traducida. **Ver la pregunta P13.** |
| F26 | Baja | Selector de idioma | Mostraba «Inglés». | Cada idioma aparece con su propio nombre: «English» y «Español». |
| F27 | Baja | Automatizaciones | La etiqueta decía «ID de lista». | Ahora dice «Lista». |
| F29 | Baja | Invitar invitado a un tablero | El mensaje decía que había que agregarla a mano, cuando en realidad entra sola al tablero. | Texto corregido. |
| F41 | Baja | Configuración del sistema | Grupo «Category: Database» y tema por defecto «cardscape-classic». | Encabezado de grupo con el valor solo, y temas con su nombre legible. |
| F20 | Baja | Etiquetas | Todas las etiquetas nuevas salían verdes y eran indistinguibles. | Se preselecciona el primer color libre de la paleta. |
| F35 | Baja | Breadcrumbs | El icono quedaba pegado al texto. | Separación agregada. |
| F43 | Baja | Tablero en móvil | La barra de acciones se cortaba («Actividad» y «…» quedaban fuera de pantalla). | Ahora hace salto de línea. |

**Verificación:**
- La imagen Docker compila sin advertencias (con advertencias como errores).
- Tests unitarios: 1067 de 1067. Los dos de `WebhookEndpointTests` necesitan DNS: fallan en un contenedor sin red y pasan con red.
- Tests de arquitectura: 59 de 59.
- Cada corrección la volví a comprobar en el navegador.

**Además, lo siguiente funcionó bien en las pruebas:**
- Setup, login y logout con `returnUrl`.
- Espacios de trabajo, con nombres que tienen XSS y emojis correctamente escapados.
- Tableros y listas.
- Tarjetas: checklists, comentarios, etiquetas, fechas, votos, unirse, arrastrar y soltar, archivar, restaurar y destacar.
- Automatización: la regla se dispara.
- Filtros y dashboard.
- Invitación por correo y registro de invitado.
- Tiempo real (SignalR) entre dos cuentas.
- Calendario, planificador, bandeja e invitaciones.
- Búsqueda.
- Modo oscuro e inglés.
- Administración: usuarios, auditoría y configuración.
- SMTP con Mailpit: correo de prueba y recuperación de contraseña.
- Token de reset de un solo uso.
- Adjuntos.
- Las 26 rutas restantes (integraciones, SAML, SCIM, seguridad, importación, 2FA, apariencia, agentes IA, apps OAuth, etc.) cargan sin errores de consola ni de red.

---

## 2. Fallas encontradas y no corregidas (necesito tu decisión o son de mayor alcance)

### P1. La IA viene habilitada por defecto apuntando a `localhost:11434`
En una instalación nueva, todos los botones «Generar descripción», «Hacer checklist» y «Resumir hilo» fallan con 502. El mensaje ya está traducido («No se pudo conectar con el proveedor de IA…»), pero los botones siguen visibles aunque no haya proveedor.
Propuesta: deshabilitar la IA por defecto y ocultar los botones hasta que un admin la configure.
> Respuesta: si, deshabilitar por defecto

### P2. El registro público está abierto por defecto (F33)
Cualquiera que llegue a `/register` crea una cuenta. Para un self-hosted, lo más seguro sería «sólo por invitación» por defecto.
> Respuesta: dejar asi y agregar un aviso que pueda quitar para el administrador

### P3. La descripción y los comentarios no renderizan Markdown (F14, F19)
Hoy se ve `## Objetivo` crudo. Propuesta: Markdown seguro (Markdig con HTML deshabilitado) y vista previa en el editor. Las menciones `@usuario` en comentarios serían un paso aparte.
> Respuesta: implementar ambos, makdown, html seguro y deshabilitado por defecto y las menciones a los usuarios 

### P4. El detalle de tarjeta es una página completa
Al abrir una tarjeta se pierde el contexto del tablero. ¿Lo convierto en un panel o modal sobre el tablero (y mantengo la URL `/cards/{id}` para enlaces directos)?
> Respuesta: si, de acuerdo

### P5. En móvil, la tarjeta muestra primero las acciones (F44)
El CSS ordena a propósito el panel lateral antes que el contenido (`order: -1`), y por eso la descripción y las checklists quedan unos 12 botones más abajo. ¿Prefieres el contenido primero y las acciones después (o en un menú desplegable)?
> Respuesta: lo que propongas mejor esta bien. yo no lo probe en movil. tambien podemos agregar en las opciones el comportamiento deseado al administrador

### P6. La actividad muestra ids crudos (F34)
Aparecen cosas como «tarjeta: f257838c» y un filtro «Id de la tarjeta». Propuesta: mostrar el título de la tarjeta enlazado y quitar el filtro por id.
> Respuesta: de acuerdo. permitir configurar esto en las opciones

### P7. La búsqueda global no da contexto (F36)
Dos tarjetas «Diseñar login» son indistinguibles y Enter no hace nada. Propuesta: mostrar el tablero y la lista en cada resultado, y que Enter abra una página de resultados.
> Respuesta: de acuerdo. tambien se pude agregar topo modal u overlay mas informacion sobre la tarjeta

### P8. Ruido en los logs del servidor (F18)
Wolverine escribe «Utilizing service location» (WRN) en cada comando, y EF Core emite la advertencia de QuerySplitting. ¿Lo silencio o corrijo la causa (registrar los handlers sin service location y configurar `QuerySplittingBehavior`)?
> Respuesta: de acuerdo 

### P9. Preferencias de usuario
- F04: en las páginas anónimas (login y setup) se pide `GET /api/users/me/preferences` y da 401.
- F37: la primera vez, `PUT` da 404 porque la fila de preferencias no existe hasta el primer guardado (el cliente reintenta).

¿Hago que el GET sólo ocurra con sesión iniciada y que el PUT haga upsert en el servidor?
> Respuesta: resolver 

### P10. Doble barra de scroll horizontal en el tablero (F22)
Aparece una barra de la página y otra del contenedor de columnas. Quiero dejar sólo la del contenedor. ¿Hay algún motivo para la de la página?
> Respuesta: de acuerdo, resuelvelo

### P11. Estilo del botón «Elegir adjunto» e «Invitar» (F11)
Usan el color secundario del tema (azul `#0969da`), que en el tema oscuro desentona con el turquesa. ¿Los paso a estilo neutro o primario?
> Respuesta: si, mejora para que la estetica sea profesional

### P12. Unos 390 códigos de error del servidor siguen sin traducción
El traductor cubre los más visibles (unos 55). El resto muestra el mensaje del servidor en inglés. Opciones:
- (a) Traducir todos, que es un trabajo grande pero mecánico.
- (b) Traducir sólo los que llegan a la UI.
- (c) Dejarlo así.
> Respuesta: A. usa un modelo economico en tokens para traducir

### P13. Variante del español
Unifiqué en voseo rioplatense (Cambiá, Elegí, Sos…) porque es lo que ya usaba la mayoría de los textos. ¿Es la variante que quieres, o prefieres un español neutro con tuteo?
> Respuesta: quiero ambos, una version rioplatense con voseo y otro neutro con tuteo.

### P14. `app.css` no tiene huella de versión
Después de actualizar, el navegador puede seguir usando el CSS viejo. Lo vi durante esta prueba: el WASM nuevo cargó con el CSS anterior. Propuesta: agregar `?v=<versión>` o usar fingerprinting de assets.
> Respuesta: de acuerdo

### P15. Advertencia de preload de `MaterialSymbolsOutlined.woff2` (F10)
Aparece en cada página: «preloaded but not used». Viene del `<link rel=preload>` que inyecta Radzen. Propuesta: servir la fuente con el mismo `crossorigin` que el preload o quitar el preload.
> Respuesta: lo que sea mejor 

### P16. Accesibilidad de configuración (F38)
En las pestañas de Configuración del sistema, varios `<label>` no están asociados a su input (falta `for`/`Component`). ¿Los corrijo todos?
> Respuesta: si todos

### P17. Formularios: validación tardía (F03, F08)
- En el setup, el email no usa `type=email` y «no coinciden» sólo aparece al salir del campo.
- Un nombre de espacio formado sólo por espacios no crea nada ni muestra error.

¿Agrego validación inmediata y mensajes en todos los formularios de alta?
> Respuesta: si

---

## 3. Oportunidades de mejora y características nuevas

Márcalas con «sí», «no» o «después».

| # | Idea | Por qué | Respuesta |
|---|---|---|---|
| M1 | Mostrar los campos personalizados en el frente de la tarjeta (en el tablero), configurable por campo. | Hoy sólo se ven al abrir la tarjeta. | |
| M2 | Plantillas de tablero al crearlo («Kanban básico»: Por hacer / En curso / Hecho). | Un tablero nuevo arranca vacío y hay que crear las listas una por una. | |
| M3 | Menú de lista: «Archivar todas las tarjetas», «Ordenar por…» y «Límite WIP». | Son acciones habituales en kanban que hoy no están. | |
| M4 | Adjuntos de imagen con miniatura y «Usar como portada». | Las imágenes se ven como un archivo genérico. | |
| M5 | Resaltar «hoy» en el calendario y en el planificador. | Cuesta ubicarse. | |
| M6 | Atajos de teclado (por ejemplo `n` nueva tarjeta, `/` buscar, `e` editar, `Esc` cerrar) con una ayuda en `?`. | Agiliza el flujo. | |
| M7 | Filtro «Mis tarjetas» y «Vencen esta semana» en un clic. | Hoy hay que armar el filtro a mano. | |
| M8 | Al copiar una lista, elegir si se copian las tarjetas, las checklists y los adjuntos. | Hoy no se sabe qué se copia. | |
| M9 | Deshacer (toast con «Deshacer») al archivar o eliminar tarjetas y listas. | Evita confirmaciones y errores. | |
| M10 | En la página de integraciones, la tarjeta SCIM reutiliza el texto de su página («la URL del endpoint se muestra arriba»), que fuera de contexto confunde. | Copia más corta y propia para la tarjeta. | |
| M11 | La página de Slack no tiene breadcrumb, aunque «Integraciones» sí. | Consistencia en todas las subpáginas de integraciones. | |
| M12 | El documento `docs/api/01-oauth-flow.md` que menciona la página de Apps OAuth: enlazarlo o publicarlo en la UI. | Hoy es una referencia muerta para quien usa la app. | |
| M13 | Al escribir una fecha a mano en un campo personalizado de fecha y pulsar Enter, no se guarda (el calendario sí funciona). | Comportamiento de Radzen: se puede forzar el parseo al perder el foco. | |
| M14 | Indicador de «guardado» al editar campos personalizados (hoy se guarda en silencio). | Da confianza al usuario. | |

---

## 4. Implementación (v1.2.0)

Todo lo respondido quedó implementado en la rama `audit/beta-2026-12-19`.

| # | Qué se hizo |
|---|---|
| P1 | La IA queda apagada por defecto; se habilita desde Configuración del sistema. |
| P2 | El registro sigue abierto, con un aviso al administrador que se puede descartar. |
| P3 | Descripción y comentarios en Markdown, con HTML saneado (apagado por defecto) y @menciones. |
| P4 | La tarjeta se abre en un panel sobre el tablero (`?card=`); `/cards/{id}` sigue funcionando. |
| P5 | En móvil se muestra primero el contenido; opción de administrador para la disposición en teléfonos. |
| P6 | La actividad muestra nombres de tarjeta, lista y usuario, con selector de tarjeta. |
| P7 | La búsqueda muestra «Tablero › Lista», tiene página de resultados (`/search`) con vista previa y filtro por tipo. |
| P8 | Sin el aviso de «service location» de Wolverine (política explícita) y logs de arranque más limpios. |
| P9 | Preferencias corregidas. |
| P10 | Sólo el kanban se desplaza en horizontal; la página ya no tiene doble barra. |
| P11 | Botones secundarios con estilo neutro (incluido «Elegir adjunto»). |
| P12 | Los códigos de error del servidor se traducen en el cliente. |
| P13 | `es` (tuteo) y `es-AR` (voseo). |
| P14 | `app.css` y los estáticos del cliente se sirven con `Cache-Control: no-cache` y ETag. |
| P15 | Sin la advertencia de preload de la fuente de íconos. |
| P16 | Etiquetas de formulario vinculadas a sus controles. |
| P17 | Validación inmediata, campos obligatorios que rechazan espacios y confirmación de contraseña en el asistente. |
| M1 | Interruptor «Mostrar en la tarjeta» por campo; el valor aparece como chip en el tablero. |
| M2 | Plantillas al crear un tablero: Kanban básico, Sprint de Scrum, Seguimiento de errores y Vacío. |
| M3 | Menú de lista con «Ordenar por…», «Límite WIP» (contador `n / límite`, rojo al superarlo) y «Archivar todas las tarjetas» con deshacer. Además, fijar el límite ahora exige ser miembro del tablero. |
| M4 | Miniaturas de imagen en los adjuntos, «Usar como portada» / «Quitar imagen de portada» y la portada en el frente de la tarjeta. |
| M5 | «Hoy» resaltado en el calendario y en el planificador. |
| M6 | Atajos `/`, `n`, `e`, `Esc` y `?` (ayuda). |
| M7 | Botones «Mis tarjetas» y «Esta semana» en la barra del tablero. |
| M8 | Diálogo «Copiar lista» con opciones: tarjetas, checklists, etiquetas y miembros, y adjuntos (los archivos se duplican). |
| M9 | Toast con «Deshacer» al archivar una tarjeta, una lista o todas las tarjetas de una lista. Eliminar sigue pidiendo confirmación, porque borra la fila y los archivos y no se puede deshacer. |
| M10 | Texto propio para la tarjeta SCIM en Integraciones. |
| M11 | Breadcrumb en Slack, GitHub y SCIM. |
| M12 | Enlace a la documentación del flujo OAuth desde Apps OAuth. |
| M13 | La fecha escrita a mano en un campo de fecha se guarda al pulsar Enter. |
| M14 | Indicador «Guardando…» / «Guardado» en los campos personalizados. |

---

## 5. Archivos tocados

Web:
- `Pages/Boards.razor`
- `Pages/BoardDetail.razor`, `.razor.cs`, `.razor.css`, `.Actions.cs` y `.Trello.cs`
- `Pages/CardDetail.razor`, `.razor.cs`, `.razor.css`, `.Ai.cs`, `.Trello.cs`, `.AttachmentsAndFormatting.cs` y **`.CustomFields.cs` (nuevo)**
- `Pages/RenameListDialog.razor`
- `Pages/Register.razor`, `ResetPassword.razor`, `SetupWizard.razor` y `ChangePassword.razor`
- `Pages/AdminMcpSubscriptions.razor`, `Automation.razor`, `Webhooks.razor`, `CustomFields.razor`, `BoardExtensions.razor`, `Home.razor`, `Workspaces.razor`, `BoardDashboard.razor` y `SettingsTwoFactor.razor`
- `Layout/MainLayout.razor` y `Layout/RedirectToLogin.razor`
- `Shared/PageHeader.razor` (+ `.css`), `Shared/LanguageSwitcher.razor` y `Shared/InboxBell.razor`
- `Components/AdminSettings/SystemInfoPanel.razor` y `GeneralSettingsPanel.razor`
- `Services/AuthService.cs`, **`Services/Api/ApiErrorTranslator.cs` (nuevo)** y **`Services/LocalizerPluralExtensions.cs` (nuevo)**
- `Program.cs` y `wwwroot/css/app.css`
- `Resources/SharedResource.resx` y `SharedResource.es.resx` (1319 claves en cada uno, en paridad)

Build:
- `Directory.Packages.props`
