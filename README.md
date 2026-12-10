# Sistema de Supervisión, Control y Registro de Inundaciones Urbanas 

Interfaz Windows Forms para el firmware STM32F411CEU6 BlackPill de sensor de agua y bomba.

- Serial: 115200 baudios, 8N1.
- DTR y RTS activados.
- El botón de calibración envía el carácter `c` (el firmware acepta `c` o `C`).
- Analiza el formato que emite el firmware:
  `Sensor: 1234 | Seco: 1000 | ON>= 1180 | Bomba: OFF`
- Muestra lectura ADC, referencia en seco, estado de bomba, nivel relativo, alertas, gráfica y registro serial.

## Abrir en Visual Studio 2026
1. Extrae el ZIP.
2. Abre `WaterPumpMonitor.csproj`.
3. Espera la restauración de NuGet.
4. Compila con Ctrl+Shift+B y ejecuta con F5.

La aplicación solo monitorea el sistema. El control automático del relé continúa en el firmware STM32.


## Indicador de nivel y alertas
La interfaz muestra un porcentaje relativo calculado a partir de `Seco` y `ON>=`.
No equivale a centímetros, litros ni porcentaje real de llenado: para eso se requiere
una calibración adicional del depósito (por ejemplo, lecturas conocidas de vacío y lleno).

- Bomba ON: indicador verde y agua detectada.
- Bomba OFF con lectura <= Seco + 80: alerta roja de nivel bajo / bomba apagada.
- Bomba OFF por encima del umbral de apagado: estado de espera amarillo.


## Control del motor
La interfaz no incluye botones ni comandos para encender o apagar manualmente el motor/bomba. El estado de la bomba se conserva únicamente como indicador de monitoreo; la lógica automática permanece en el firmware STM32.


La interfaz muestra únicamente información del sensor y del nivel de agua. No presenta indicadores, estados ni controles de la bomba o del relé.
