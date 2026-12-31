using System.Collections.Generic;
using Colossal;

namespace TrafficLanesMarkings.Localization
{
    public class LocaleES : IDictionarySource
    {
        private readonly TLMSetting _setting;
        public LocaleES(TLMSetting setting) { _setting = setting; }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { _setting.GetSettingsLocaleID(), "Traffic, Lanes & Markings" },
                { _setting.GetOptionTabLocaleID(TLMSetting.kSection), "Principal" },

                { _setting.GetOptionGroupLocaleID(TLMSetting.kEdgeGroup), "Línea de borde junto al bordillo" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kParkingGroup), "Marcas de aparcamiento en línea" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kAutoMarkingsGroup), "Marcas viales según normas de tráfico" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.AutoMarkingsEnabled)), "Pintar marcas según normas de tráfico" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.AutoMarkingsEnabled)),
                    "Pinta lo que exigen las normas de tráfico donde el juego no dibuja nada: una línea de detención en el carril que debe detenerse ante una señal de stop o un semáforo, dientes de tiburón (triángulos de ceda el paso) en el que debe ceder el paso y una línea continua antes de la intersección entre carriles que no permiten cambiar de carril en su interior (solo cuando una política de la ciudad lo permite en el resto). Las líneas de aparcamiento en línea se omiten en el lado de la carretera donde esté prohibido aparcar. Las intersecciones configuradas en modo manual en el editor de marcas viales y aquellas que ya tengan marcas dibujadas a mano no reciben ninguno de estos elementos; las líneas dibujadas a mano prevalecen siempre. Desactivado: las marcas se dibujan como antes. Se aplica al instante." },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kSegmentGroup), "Editor de marcas — división de segmentos" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kSegmentDevGroup), "División de segmentos — ajuste fino" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kInterfaceGroup), "Interfaz" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kMaintenanceGroup), "Mantenimiento" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kKeybindGroup), "Herramientas y atajos de teclado" },

                { _setting.GetOptionGroupLocaleID(TLMSetting.kOverlayGroup), "Superposiciones" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kOtherModsGroup), "Otros mods" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OtherModLanes)), "Cuando otro mod gestiona los carriles" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OtherModLanes)),
                    "Solo un mod puede construir los carriles de tráfico del juego. Esto decide quién lo hace cuando otro mod, como Traffic, también quiere encargarse. Preguntarme: el otro mod los construye por ahora y un aviso te permite elegir. El otro mod los construye: Conectores de carriles, Flechas de carril, Señales de prioridad y Límites de velocidad se desactivan en Traffic, Lanes & Markings, así como sus reglas de cambio de sentido, cambio de carril y giro en rojo; las marcas viales y todo lo demás siguen funcionando. Traffic, Lanes & Markings los construye: se desactiva el constructor de carriles del otro mod, por lo que sus herramientas y las reglas creadas con él dejan de hacer efecto. Se aplica la próxima vez que inicies el juego. Sin un mod de este tipo, esta opción no cambia nada." },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.AskMe), "Preguntarme" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.OtherMod), "El otro mod los construye (TLM solo hace las marcas)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.TLM), "TLM los construye" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OtherModLights)), "Cuando otro mod gestiona los semáforos" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OtherModLights)),
                    "Decide quién controla los semáforos cuando otro mod, como Traffic Lights Enhancement o Traffic Manager, también lo hace. Preguntarme: ambos se ejecutan por ahora y un aviso te permite elegir. El otro mod los gestiona: los semáforos manuales y temporizados se desactivan en Traffic, Lanes & Markings; lo que hayas configurado con ellos sigue guardado, y Alternar semáforos y giro en rojo siguen funcionando. TLM los gestiona: no es posible con Traffic Lights Enhancement ni Traffic Manager, así que con ellos se te volverá a preguntar. Ejecutar ambos: ambos mods funcionan y no se te pregunta. Se aplica la próxima vez que inicies el juego. Sin un mod de este tipo, esta opción no cambia nada." },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.AskMe), "Preguntarme" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.OtherMod), "El otro mod los gestiona (herramientas de semáforos de TLM desactivadas)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.TLM), "TLM los gestiona" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.Both), "Ejecutar ambos" },

                // Mensajes sobre otros mods. {NAME} y {MOD}: el mod implicado ({MOD}
                // muestra "el otro mod" cuando TLM no pudo identificar cuál); {BUILDER}: el mod que
                // realiza o realizaba la función; {PART}: uno de los textos Part; {LIST}: nombres de mods.
                { LocaleEN.OtherModsId("Title.Disabled"), "TLM FUE DESACTIVADO EXTERNAMENTE" },
                { LocaleEN.OtherModsId("Title.Patched"), "OTRO MOD MODIFICA CÓMO FUNCIONA TLM" },
                { LocaleEN.OtherModsId("Title.SameJob"), "OTRO MOD REALIZA LA MISMA FUNCIÓN QUE TLM" },
                { LocaleEN.OtherModsId("Part.Lanes"), "sistema de carriles" },
                { LocaleEN.OtherModsId("Part.Routes"), "sistema de rutas" },
                { LocaleEN.OtherModsId("Part.Markings"), "sistema de marcas viales" },
                { LocaleEN.OtherModsId("NoName"), "TLM no pudo determinar cuál es" },
                { LocaleEN.OtherModsId("OtherMod"), "el otro mod" },
                { LocaleEN.OtherModsId("Body.DisabledLikely"), "El {PART} de TLM se desactivó en segundo plano, y no por parte de TLM. Lo más probable es que haya sido {NAME}, otro mod instalado que hace la misma función; TLM no puede saberlo con certeza. TLM no está roto, fue desactivado desde fuera." },
                { LocaleEN.OtherModsId("Body.DisabledUnknown"), "Otro mod instalado desactivó el {PART} de TLM en segundo plano sin avisarte, y TLM no pudo identificar qué mod fue. TLM no está roto, fue desactivado desde fuera." },
                { LocaleEN.OtherModsId("Body.Lookalikes"), "Mods instalados con una parte similar al {PART} de TLM, lo cual no demuestra nada: {LIST}." },
                { LocaleEN.OtherModsId("Body.GameBack"), "Otro mod instalado volvió a activar el {PART} propio del juego junto al de TLM, y TLM no pudo identificar qué mod fue. Solo puede funcionar uno de los dos: ejecutar ambos a la vez puede cerrar el juego inesperadamente." },
                { LocaleEN.OtherModsId("Body.SecondBuilder"), "Otro mod instalado ({NAME}) ejecuta su propio {PART} junto al de TLM. Solo puede funcionar uno de los dos: ejecutar ambos a la vez puede cerrar el juego inesperadamente. TLM no está roto." },
                { LocaleEN.OtherModsId("Body.Patched"), "Otro mod instalado ({NAME}) ha modificado internamente el {PART} de TLM y puede impedir que funcione, sin avisarte. TLM no está roto." },
                { LocaleEN.OtherModsId("Body.Left"), "Otro mod instalado ({NAME}) realiza la misma función que el {PART} de TLM, y solo un mod puede encargarse de ello. TLM no está roto: dejó que se encargara {MOD} al iniciar el juego." },
                { LocaleEN.OtherModsId("Now.Mod"), "En esta sesión {BUILDER} realiza la función y el {PART} de TLM está desactivado." },
                { LocaleEN.OtherModsId("Now.Game"), "En esta sesión el {PART} propio del juego realiza la función y el de TLM está desactivado." },
                { LocaleEN.OtherModsId("Now.Tlm"), "TLM no ha encontrado ahora mismo ningún otro mod que realice esa función, así que el {PART} propio de TLM está activo y se encarga durante esta sesión." },
                { LocaleEN.OtherModsId("Done.SwitchedOn"), "Según lo que elegiste en las opciones, TLM volvió a activar su propio {PART}." },
                { LocaleEN.OtherModsId("Done.GameOff"), "TLM volvió a desactivar el propio del juego, de modo que el de TLM realiza la función." },
                { LocaleEN.OtherModsId("Done.StoodDown"), "Según lo que elegiste en las opciones, el {PART} propio de TLM realiza la función y la parte equivalente en {BUILDER} se desactivó para esta sesión." },
                { LocaleEN.OtherModsId("Done.Unpatched"), "TLM retiró ese cambio para esta sesión." },
                { LocaleEN.OtherModsId("Done.PatchLeft"), "TLM no pudo retirar ese cambio. Si las carreteras nuevas se crean sin carriles, elimina {MOD} y reinicia el juego." },
                { LocaleEN.OtherModsId("Lost.Tlm.Lanes"), "Si mantienes {MOD}, esto no funcionará en TLM: Conectores de carriles, Flechas de carril, Señales de prioridad, Límites de velocidad y las reglas y políticas de cambio de sentido, cambio de carril y giro en rojo. Seguirán funcionando: el editor de marcas viales y todas sus funciones, los semáforos (alternar, manuales y temporizados), las restricciones de aparcamiento, las restricciones de vehículos, los pasos de peatones y los ajustes de ciudad." },
                { LocaleEN.OtherModsId("Lost.Tlm.Routes"), "Si mantienes {MOD}, las Restricciones de vehículos y la política de carril bus no funcionarán en TLM. Todo lo demás seguirá funcionando." },
                { LocaleEN.OtherModsId("Lost.Tlm.Markings"), "El editor de marcas viales está desactivado hasta que se reinicie el juego." },
                { LocaleEN.OtherModsId("Lost.IfTlm.Lanes"), "Si TLM toma el control, dejarán de funcionar las herramientas de carriles y las reglas creadas con {MOD}." },
                { LocaleEN.OtherModsId("Lost.IfTlm.Routes"), "Si TLM toma el control, dejarán de funcionar el sistema de rutas y sus efectos sobre los vehículos en {MOD}." },
                { LocaleEN.OtherModsId("Lost.Other"), "En esta sesión no funcionan las herramientas de carriles ni las reglas creadas con {BUILDER}." },
                { LocaleEN.OtherModsId("When.Tlm"), "REINICIO NECESARIO: si dejas que TLM tome el control, reinicia el juego. Hasta el reinicio no cambiará nada." },
                { LocaleEN.OtherModsId("When.Keep"), "TLM seguirá realizando la función hasta que cierres el juego. Mantener {MOD} surtirá efecto la próxima vez que lo inicies." },
                { LocaleEN.OtherModsId("Where"), "Puedes cambiar esta elección en Opciones → Traffic, Lanes & Markings → Otros mods; el cambio se aplicará a partir del siguiente inicio del juego." },
                { LocaleEN.OtherModsId("Button.Keep.Lanes"), "Mantener {MOD} (solo marcas en TLM)" },
                { LocaleEN.OtherModsId("Button.Keep.Routes"), "Mantener {MOD} (sin restricciones de vehículos en TLM)" },
                { LocaleEN.OtherModsId("Button.Tlm"), "Dejar que TLM tome el control" },
                { LocaleEN.OtherModsId("Button.Tlm.Restart"), "Dejar que TLM tome el control (requiere reinicio)" },
                { LocaleEN.OtherModsId("TownRoadLane.Title"), "Traffic, Lanes & Markings: Town Road Lane está instalado" },
                { LocaleEN.OtherModsId("TownRoadLane.Body"), "TLM realiza la función de Town Road Lane y ha desactivado su sistema de marcas viales para esta sesión. Las herramientas de Town Road Lane no funcionarán. TLM no importa las marcas que dibujaste con ese mod: vuelve a dibujarlas en TLM. Por favor, anula la suscripción a Town Road Lane." },
                { LocaleEN.OtherModsId("Lights.Title"), "OTRO MOD TAMBIÉN GESTIONA LOS SEMÁFOROS" },
                { LocaleEN.OtherModsId("Lights.When"), "SIN REINICIO: tu respuesta se aplica al instante." },
                { LocaleEN.OtherModsId("Lights.Body"), "Otro mod instalado ({MOD}) gestiona sus propios semáforos, y TLM incluye semáforos manuales y temporizados. Ambos pueden controlar los semáforos de la misma intersección. Hasta que elijas, ambos seguirán activos." },
                { LocaleEN.OtherModsId("Lights.IfMod"), "Si {MOD} los gestiona, los semáforos manuales y temporizados se desactivan en TLM. Los semáforos que ya configuraste seguirán guardados, pero sin efecto. Alternar semáforos, el giro en rojo y el resto de TLM no se ven afectados por esta elección." },
                { LocaleEN.OtherModsId("Lights.IfBoth"), "Si ejecutas ambos, no se desactiva ninguna herramienta. Configura cada intersección en solo uno de los dos mods o sus semáforos podrían funcionar mal." },
                { LocaleEN.OtherModsId("Lights.NoTlm"), "TLM no puede sustituir la gestión de semáforos ({MOD}): las intersecciones configuradas en ese mod se quedarían con semáforos que nunca cambian. Si quieres usar solo los semáforos de TLM, elimina {MOD} —o desactiva sus semáforos en sus propias opciones si dispone de ellas— y reinicia el juego." },
                { LocaleEN.OtherModsId("Lights.Button.Keep"), "{MOD} los gestiona (herramientas de semáforos de TLM desactivadas)" },
                { LocaleEN.OtherModsId("Lights.Button.Both"), "Ejecutar ambos" },

                // Aviso tras un cambio en una carretera que hizo que TLM descartara ajustes.
                // {LIST}: los textos siguientes, uno por tipo; {COUNT}: cuántos de ese tipo.
                { LocaleEN.DroppedId("Title"), "Carretera modificada" },
                { LocaleEN.DroppedId("Text"), "Ajustes de TLM eliminados: {LIST}" },
                { LocaleEN.DroppedId("LaneConnector.One"), "{COUNT} conector de carriles" },
                { LocaleEN.DroppedId("LaneConnector.More"), "{COUNT} conectores de carriles" },
                { LocaleEN.DroppedId("LaneArrow.One"), "flechas de carril de {COUNT} carril" },
                { LocaleEN.DroppedId("LaneArrow.More"), "flechas de carril de {COUNT} carriles" },
                { LocaleEN.DroppedId("PrioritySign.One"), "{COUNT} señal de prioridad" },
                { LocaleEN.DroppedId("PrioritySign.More"), "{COUNT} señales de prioridad" },
                { LocaleEN.DroppedId("JunctionRule.One"), "restricciones de intersección de {COUNT} carretera" },
                { LocaleEN.DroppedId("JunctionRule.More"), "restricciones de intersección de {COUNT} carreteras" },
                { LocaleEN.DroppedId("TrafficLightProgram.One"), "{COUNT} programa de semáforos" },
                { LocaleEN.DroppedId("TrafficLightProgram.More"), "{COUNT} programas de semáforos" },
                { LocaleEN.DroppedId("TrafficLightRoad.One"), "{COUNT} carretera en un programa de semáforos" },
                { LocaleEN.DroppedId("TrafficLightRoad.More"), "{COUNT} carreteras en programas de semáforos" },
                { LocaleEN.DroppedId("LaneSpeedLimit.One"), "{COUNT} límite de velocidad de carril" },
                { LocaleEN.DroppedId("LaneSpeedLimit.More"), "{COUNT} límites de velocidad de carril" },
                { LocaleEN.DroppedId("VehicleRestriction.One"), "{COUNT} restricción de vehículos" },
                { LocaleEN.DroppedId("VehicleRestriction.More"), "{COUNT} restricciones de vehículos" },
                { LocaleEN.DroppedId("RoadLine.One"), "{COUNT} línea vial modificada" },
                { LocaleEN.DroppedId("RoadLine.More"), "{COUNT} líneas viales modificadas" },
                { LocaleEN.DroppedId("RoadDrawing.One"), "{COUNT} línea o relleno dibujado en la carretera" },
                { LocaleEN.DroppedId("RoadDrawing.More"), "{COUNT} líneas o rellenos dibujados en la carretera" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentJunctionRestrictions)), "Restricciones de intersección" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentJunctionRestrictions)),
                    "Mantiene visibles en el mapa los iconos de restricciones de intersección siempre que la caja de herramientas de TLM esté abierta, independientemente de la herramienta activa. Solo se muestra lo que hayas modificado (pasos de peatones, cambios de sentido, cambios de carril, giro en rojo) y no se puede hacer clic en los iconos hasta activar la herramienta de Restricciones de intersección." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentLaneConnectors)), "Conectores de carriles" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentLaneConnectors)),
                    "Mantiene dibujadas en el mapa las conexiones de carriles que hayas creado siempre que la caja de herramientas de TLM esté abierta, independientemente de la herramienta activa. No pueden editarse hasta activar la herramienta de Conectores de carriles." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateLaneConnectorTool)), "Activar herramienta de conectores de carriles" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateLaneConnectorTool)),
                    "Activa o desactiva la herramienta de Conectores de carriles. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleLaneConnectorToolBinding)), "Alternar conectores de carriles (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleLaneConnectorToolBinding)),
                    "Activa o desactiva la herramienta de Conectores de carriles: selecciona una intersección, haz clic en un carril de entrada y después en los carriles de salida hacia los que puede dirigirse. Por defecto: Ctrl+Shift+C. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.StayInLaneBinding)), "Mantener el carril (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.StayInLaneBinding)),
                    "En la herramienta de Conectores de carriles, con una intersección seleccionada: conecta cada carril con el que sigue recto, impidiendo cambiar de carril dentro de la intersección. Pulsa de nuevo para alternar: ambos sentidos, un sentido, el otro, sin conectores. Para intersecciones de hasta cuatro carreteras. Por defecto: Ctrl+S. Solo actúa mientras esta herramienta está activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentPrioritySigns)), "Señales de prioridad" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentPrioritySigns)),
                    "Mantiene en el mapa las señales de prioridad, ceda el paso y stop que hayas colocado siempre que la caja de herramientas de TLM esté abierta, independientemente de la herramienta activa. No se puede hacer clic en los iconos hasta activar la herramienta de Señales de prioridad." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivatePrioritySignTool)), "Activar herramienta de señales de prioridad" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivatePrioritySignTool)),
                    "Activa o desactiva la herramienta de Señales de prioridad. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.TogglePrioritySignToolBinding)), "Alternar señales de prioridad (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.TogglePrioritySignToolBinding)),
                    "Activa o desactiva la herramienta de Señales de prioridad: selecciona una intersección y haz clic en el icono de cada carretera entrante para alternar entre sin señal, prioridad, ceda el paso y stop. Por defecto: Ctrl+Shift+P. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateLaneArrowTool)), "Activar herramienta de flechas de carril" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateLaneArrowTool)),
                    "Activa o desactiva la herramienta de Flechas de carril. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleLaneArrowToolBinding)), "Alternar flechas de carril (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleLaneArrowToolBinding)),
                    "Activa o desactiva la herramienta de Flechas de carril: selecciona una intersección y haz clic en los botones de izquierda, recto y derecha de cada carril de entrada. Por defecto: Ctrl+Shift+A. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.DedicatedTurningLanesBinding)), "Carriles exclusivos de giro (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.DedicatedTurningLanesBinding)),
                    "En la herramienta de Flechas de carril, con una intersección seleccionada: asigna a cada acceso carriles separados para girar y para seguir recto. Pulsa de nuevo para pasar al siguiente esquema; tras el último, la intersección vuelve a las flechas del juego. Alt+clic en el botón de un carril hace lo mismo para un solo acceso. Por defecto: Ctrl+D. Solo actúa mientras esta herramienta está activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateJunctionRestrictionTool)), "Activar herramienta de restricciones de intersección" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateJunctionRestrictionTool)),
                    "Activa o desactiva la herramienta de Restricciones de intersección. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleJunctionRestrictionToolBinding)), "Alternar restricciones de intersección (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleJunctionRestrictionToolBinding)),
                    "Activa o desactiva la herramienta de Restricciones de intersección: selecciona una intersección y haz clic en los iconos de sus accesos para alternar pasos de peatones, cambios de sentido, cambios de carril y giro en rojo. Por defecto: Ctrl+Shift+J. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ResetSelectionBinding)), "Restablecer selección (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ResetSelectionBinding)),
                    "Mientras una herramienta de TLM tiene una intersección seleccionada, la devuelve a la configuración original del juego: Restricciones de intersección restablece sus pasos de peatones, Conectores de carriles elimina sus conectores, Flechas de carril elimina sus flechas y Señales de prioridad quita sus señales. En Límites de velocidad selecciona \"velocidad propia de la carretera\". Por defecto: Supr (Delete). Solo actúa mientras alguna de esas herramientas está activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentSpeedLimits)), "Límites de velocidad" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentSpeedLimits)),
                    "Mantiene en el mapa los límites de velocidad que hayas fijado siempre que la caja de herramientas de TLM esté abierta, independientemente de la herramienta activa. No se puede hacer clic en los iconos hasta activar la herramienta de Límites de velocidad." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateSpeedLimitTool)), "Activar herramienta de límites de velocidad" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateSpeedLimitTool)),
                    "Activa o desactiva la herramienta de Límites de velocidad. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleSpeedLimitToolBinding)), "Alternar límites de velocidad (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleSpeedLimitToolBinding)),
                    "Activa o desactiva la herramienta de Límites de velocidad: elige una velocidad en su ventana y haz clic en una carretera o vía para establecer su límite. Por defecto: Ctrl+Shift+L. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedLimitUpBinding)), "Límites de velocidad: siguiente velocidad superior (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedLimitUpBinding)),
                    "En la herramienta de Límites de velocidad: selecciona la siguiente velocidad más alta. Por defecto: =. Solo actúa mientras esta herramienta está activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedLimitDownBinding)), "Límites de velocidad: siguiente velocidad inferior (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedLimitDownBinding)),
                    "En la herramienta de Límites de velocidad: selecciona la siguiente velocidad más baja. Por defecto: -. Solo actúa mientras esta herramienta está activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedLimitUnlimitedBinding)), "Límites de velocidad: sin límite (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedLimitUnlimitedBinding)),
                    "En la herramienta de Límites de velocidad: selecciona \"sin límite\", para que los vehículos circulen a su velocidad máxima. Por defecto: /. Solo actúa mientras esta herramienta está activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedUnitMph)), "Velocidades en mph" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedUnitMph)),
                    "La herramienta de Límites de velocidad muestra y selecciona velocidades en millas por hora en lugar de kilómetros por hora. Solo afecta a la visualización; los límites establecidos no cambian. El mismo selector está en la ventana de la herramienta." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentParkingRestrictions)), "Restricciones de aparcamiento" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentParkingRestrictions)),
                    "Mantiene en el mapa las prohibiciones de aparcamiento junto al bordillo que hayas fijado siempre que la caja de herramientas de TLM esté abierta, independientemente de la herramienta activa. No se puede hacer clic en los iconos hasta activar la herramienta de Restricciones de aparcamiento." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateParkingRestrictionTool)), "Activar herramienta de restricciones de aparcamiento" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateParkingRestrictionTool)),
                    "Activa o desactiva la herramienta de Restricciones de aparcamiento. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleParkingRestrictionToolBinding)), "Alternar restricciones de aparcamiento (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleParkingRestrictionToolBinding)),
                    "Activa o desactiva la herramienta de Restricciones de aparcamiento: haz clic en un lado de una carretera, o en su icono, para prohibir o volver a permitir el aparcamiento allí. Por defecto: Ctrl+Shift+K. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentVehicleRestrictions)), "Restricciones de vehículos" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentVehicleRestrictions)),
                    "Mantiene un marcador en cada carretera con restricciones de vehículos siempre que la caja de herramientas de TLM esté abierta, independientemente de la herramienta activa. Abre la herramienta de Restricciones de vehículos para verlas y modificarlas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateVehicleRestrictionTool)), "Activar herramienta de restricciones de vehículos" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateVehicleRestrictionTool)),
                    "Activa o desactiva la herramienta de Restricciones de vehículos. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleVehicleRestrictionToolBinding)), "Alternar restricciones de vehículos (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleVehicleRestrictionToolBinding)),
                    "Activa o desactiva la herramienta de Restricciones de vehículos: apunta a una carretera y haz clic en un icono de vehículo para prohibir o volver a permitir ese tipo de vehículo en los carriles de ese sentido. Por defecto: Ctrl+Shift+V. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentTrafficLightPrograms)), "Semáforos manuales y temporizados" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentTrafficLightPrograms)),
                    "Mantiene un marcador en cada intersección bajo control manual o con un programa temporizado siempre que la caja de herramientas de TLM esté abierta, independientemente de la herramienta activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateManualTrafficLightTool)), "Activar herramienta de semáforos manuales" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateManualTrafficLightTool)),
                    "Activa o desactiva la herramienta de Semáforos manuales. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleManualTrafficLightToolBinding)), "Alternar semáforos manuales (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleManualTrafficLightToolBinding)),
                    "Activa o desactiva la herramienta de Semáforos manuales: haz clic en una intersección con semáforos y luego en sus señales para cambiarlas entre rojo y verde. Por defecto: Ctrl+Shift+N. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateTimedTrafficLightTool)), "Activar herramienta de semáforos temporizados" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateTimedTrafficLightTool)),
                    "Activa o desactiva la herramienta de Semáforos temporizados. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleTimedTrafficLightToolBinding)), "Alternar semáforos temporizados (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleTimedTrafficLightToolBinding)),
                    "Activa o desactiva la herramienta de Semáforos temporizados: haz clic en una intersección con semáforos y crea un programa de fases en la ventana que se abre. Por defecto: Ctrl+Shift+G. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateAdjustRoadsTool)), "Activar herramienta de ajustar carreteras" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateAdjustRoadsTool)),
                    "Activa o desactiva la herramienta de Ajustar carreteras. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleAdjustRoadsToolBinding)), "Alternar ajustar carreteras (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleAdjustRoadsToolBinding)),
                    "Activa o desactiva la herramienta de Ajustar carreteras: elige un tramo de carreteras y luego aplica o elimina conjuntos de reglas a lo largo de él (vía prioritaria, carretera de alta prioridad, glorieta) desde su ventana. Por defecto: Ctrl+Shift+R. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateEditNetworkTool)), "Activar herramienta de editar red" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateEditNetworkTool)),
                    "Activa o desactiva la herramienta de Editar red. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleEditNetworkToolBinding)), "Alternar editar red (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleEditNetworkToolBinding)),
                    "Activa o desactiva la herramienta de Editar red: apunta a una carretera y haz clic para añadir un nodo allí, dividiendo la carretera en dos. Por defecto: Ctrl+Shift+E. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OverlayOpacity)), "Opacidad de las superposiciones" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OverlayOpacity)),
                    "Nivel de opacidad de los iconos que las herramientas dibujan sobre el mapa, como los iconos de semáforos en las intersecciones. Valores más bajos dejan ver mejor la ciudad. Se aplica al instante." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.IconSize)), "Tamaño de los iconos" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.IconSize)),
                    "Tamaño de los iconos que las herramientas dibujan sobre el mapa. Los iconos más grandes son más fáciles de pulsar; los más pequeños tapan menos la carretera." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)), "Eliminar todos los semáforos" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)),
                    "Desactiva los semáforos en todas las intersecciones de la ciudad cargada. Los pasos a nivel conservan sus señales porque el juego las exige. Las nuevas intersecciones en carreteras grandes seguirán teniendo semáforos al construirse, salvo que se desactive la política de la ciudad \"Añadir semáforos automáticamente\" (Ajustes de ciudad, Políticas); usa la herramienta Alternar semáforos para modificar intersecciones concretas. Solo disponible con una ciudad cargada." },
                { _setting.GetOptionWarningLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)),
                    "¿Eliminar los semáforos de todas las intersecciones de esta ciudad? Esta acción no se puede deshacer, salvo volviéndolos a añadir intersección por intersección." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateTrafficLightTool)), "Activar herramienta de semáforos" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateTrafficLightTool)),
                    "Activa o desactiva la herramienta de Alternar semáforos. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleTrafficLightToolBinding)), "Alternar herramienta de semáforos (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleTrafficLightToolBinding)),
                    "Activa o desactiva la herramienta de Alternar semáforos: haz clic en una intersección para añadir o quitar sus semáforos. Por defecto: Ctrl+Shift+T. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba o la caja de herramientas." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EdgeLineEnabled)), "Línea de borde en carreteras urbanas" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EdgeLineEnabled)),
                    "Añade la línea de borde junto al bordillo en las carreteras urbanas normales (carriles de coche de 3 m), igual que en las autopistas. Los cambios se aplican tras reiniciar el juego." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EdgeLineStyle)), "Estilo de línea de borde" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EdgeLineStyle)),
                    "Estilo de malla usado solo para la línea de borde automática junto al bordillo; las líneas dibujadas con la herramienta de marcas conservan su propio estilo. Las opciones \"G87\" requieren el mod [G87] Road Markings; si no está instalado, usan la versión original del juego. Los cambios se aplican tras reiniciar el juego." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.YellowLeftLineEnabled)), "Línea de borde izquierda amarilla (EE. UU.)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.YellowLeftLineEnabled)),
                    "En ciudades con temática norteamericana, las carreteras de sentido único y las divididas añaden una línea amarilla en el borde izquierdo (junto a la mediana) de la calzada, al estilo estadounidense; la línea blanca permanece junto al bordillo. No afecta a las ciudades con temática europea. Los cambios se aplican tras reiniciar el juego." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingMarkingsEnabled)), "Marcar zonas de aparcamiento en línea" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingMarkingsEnabled)),
                    "Dibuja una línea a lo largo de las zonas de aparcamiento en línea con un trazo transversal en cada extremo del bloque. Las carreteras sin subcarril Parking Lane 2 (sentido único de 3 carriles, variantes asimétricas) quedan sin marcar — misma cobertura que en la v1.1. Los cambios se aplican tras reiniciar el juego." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingLineStyle)), "Estilo de línea de aparcamiento" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingLineStyle)),
                    "La línea longitudinal dibujada a lo largo de la zona de aparcamiento. Las opciones \"G87\" requieren el mod [G87] Road Markings. Los cambios se aplican tras reiniciar el juego." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingEndStyle)), "Estilo de trazo final de aparcamiento" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingEndStyle)),
                    "El corto trazo perpendicular al principio y al final de un bloque de aparcamiento. \"Ninguna\" desactiva los trazos. Las opciones \"G87\" requieren el mod [G87] Road Markings. Los cambios se aplican tras reiniciar el juego." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentMinLengthM)), "Longitud mínima de segmento (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentMinLengthM)),
                    "Cuando las líneas dibujadas se cruzan, se dividen en segmentos (cada uno puede ocultarse o cambiar de estilo). Los segmentos más cortos que este valor se fusionan con el vecino. Menor = segmentos más finos en marcas muy densas; mayor = menos fragmentos diminutos por líneas que solo se rozan. Por defecto: 1,0 m. Se aplica a una intersección la próxima vez que se editan sus líneas y en todas al recargar la partida." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentAnchorDeadZoneM)), "Zona muerta alrededor de puntos de anclaje (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentAnchorDeadZoneM)),
                    "Los cruces más cercanos a este valor respecto al extremo de una línea no la dividen. Las líneas que salen del mismo punto de anclaje se solapan durante el primer metro o dos; sin esta zona muerta, ese solapamiento genera microsegmentos fantasma. Menor = permite divisiones más cerca de los puntos; mayor = comportamiento más estable junto a los anclajes. Por defecto: 2,0 m. Se aplica a una intersección la próxima vez que se editan sus líneas y en todas al recargar la partida." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentMinCrossingAngleDeg)), "Ángulo mínimo de cruce (°)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentMinCrossingAngleDeg)),
                    "Dos líneas que se encuentran con un ángulo menor que este valor cuentan como roce, no como cruce — sin división. Con 0° cada contacto divide, y las líneas casi paralelas pueden producir grupos de microsegmentos. Por defecto: 8°. Se aplica a una intersección la próxima vez que se editan sus líneas y en todas al recargar la partida." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentHitClusterM)), "Radio de agrupación de cruces (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentHitClusterM)),
                    "Un cruce muy oblicuo se detecta como varios puntos de intersección casi idénticos; los puntos dentro de este radio se unifican en una sola división. Menor = sobreviven más de esos casi duplicados como divisiones separadas. Por defecto: 1,5 m. Se aplica a una intersección la próxima vez que se editan sus líneas y en todas al recargar la partida." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleToolboxBinding)), "Caja de herramientas" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleToolboxBinding)),
                    "Abre y cierra la caja de herramientas, igual que el botón de la fila superior izquierda." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateMarkingTool)), "Activar herramienta de marcas viales" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateMarkingTool)),
                    "Activa o desactiva la herramienta de personalización de marcas viales por nodo. Igual que el atajo de teclado de abajo, pero funciona siempre (un botón no puede ser interceptado por otros mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleMarkingToolBinding)), "Alternar herramienta de marcas viales (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleMarkingToolBinding)),
                    "Activa o desactiva la herramienta de personalización de marcas viales por nodo. Por defecto: Ctrl+M. Si el atajo no funciona (otro mod lo intercepta), usa el botón de arriba." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.CycleMarkingStyleBinding)), "Cambiar estilo de marca vial (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.CycleMarkingStyleBinding)),
                    "Mientras la herramienta de marcas viales está activa, alterna entre Continua → Discontinua → … El estilo elegido se usa para la SIGUIENTE línea que dibujes. Por defecto: Y. El color de los puntos de extremo refleja el estilo actual." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EnterAreaModeBinding)), "Iniciar polígono de área (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EnterAreaModeBinding)),
                    "Con un nodo seleccionado, inicia el modo de polígono de área: haz clic en los puntos de anclaje para crear una zona rellena. Pulsa la misma tecla de nuevo o Esc para cancelar. Por defecto: A." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.CycleAreaStyleBinding)), "Cambiar estilo de área (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.CycleAreaStyleBinding)),
                    "Mientras la herramienta de marcas viales está activa, alterna el estilo de relleno para la SIGUIENTE área que cierres (Relleno liso → Cuadrícula de bloqueo → Franjas blancas → Franjas amarillas → Carril bici verde → Carril bus rojo → volver al inicio). Por defecto: U. Los estilos G87 pasan a Relleno liso si G87 no está instalado." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.CopyMarkingsBinding)), "Copiar marcas viales (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.CopyMarkingsBinding)),
                    "En la herramienta de marcas viales, con una intersección seleccionada: copia sus líneas y rellenos dibujados a mano, sus puntos desplazados, su interruptor de \"marcas viales originales\" y el interruptor de pintura de paso de peatones de cada carretera. Con una carretera seleccionada: copia sus líneas y rellenos dibujados a mano, sus puntos desplazados, cómo se dibuja cada línea del juego y su interruptor de \"marcas viales originales\". La copia se conserva hasta cerrar el juego; no se guarda con la ciudad. Por defecto: Ctrl+C. Solo actúa mientras esta herramienta está activa." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PasteMarkingsBinding)), "Pegar marcas viales (atajo)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PasteMarkingsBinding)),
                    "En la herramienta de marcas viales, con una intersección seleccionada: reemplaza sus marcas dibujadas a mano por las copiadas, carretera por carretera en sentido horario y punto por punto a través de cada carretera, y establece su interruptor de \"marcas viales originales\" y el interruptor de pintura de paso de peatones de cada carretera según lo copiado. Con una carretera seleccionada: reemplaza sus marcas dibujadas a mano por las copiadas de una carretera, punto por punto a lo ancho y fila por fila a lo largo, y ajusta cómo se dibujan las líneas del juego y su interruptor de \"marcas viales originales\". No se puede pegar la copia de una intersección en una carretera ni la de una carretera en una intersección. Cualquier línea o relleno sin punto coincidente se omite. Si la intersección o carretera ya tiene marcas, pide una segunda pulsación. Por defecto: Ctrl+V. Solo actúa mientras esta herramienta está activa." },

                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolid), "Blanca continua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolidThick), "Blanca continua (gruesa)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteDashed), "Blanca discontinua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.YellowSolid), "Amarilla continua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolid_G87), "Blanca continua (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteDashed_G87), "Blanca discontinua (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.YellowSolid_G87), "Amarilla continua (G87)" },

                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashedDense), "Blanca discontinua (densa)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashed), "Blanca discontinua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteSolid), "Blanca continua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowDashed), "Amarilla discontinua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowSolid), "Amarilla continua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteSolid_G87), "Blanca continua (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashed_G87), "Blanca discontinua (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowSolid_G87), "Amarilla continua (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowDashed_G87), "Amarilla discontinua (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.BlueSolid_G87), "Azul continua (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.BlueDashed_G87), "Azul discontinua (G87)" },

                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.None), "Ninguna" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteSolid), "Blanca continua" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteSolidThick), "Blanca continua (gruesa)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteTerminal_G87), "Línea terminal blanca (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.YellowTerminal_G87), "Línea terminal amarilla (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.BlueSolid_G87), "Azul continua (G87)" },
            };
        }

        public void Unload() { }
    }
}
