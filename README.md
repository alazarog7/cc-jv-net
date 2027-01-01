# Juez virtual de C#

API en .NET 11 + SQLite que compila un `.cs`, lo ejecuta aislado contra cada caso de prueba y compara su salida.

Requisitos: Windows 10 o posterior, SDK de .NET 11 y `git` en el PATH. No necesita administrador.

```powershell
dotnet run --project src/Judge.Api      # http://localhost:5080
dotnet test --solution CcJvNet.slnx
```

## Uso

```bash
curl -X POST localhost:5080/api/problem -H "Content-Type: application/json" -d '{"code":"789","name":"Doble"}'
curl -X PUT  localhost:5080/api/problem/789 -H "Content-Type: application/json" -d '{"name":"El doble"}'
curl -X POST localhost:5080/api/problem/789/io -F input=@entrada.txt -F output=@salida.txt
curl -X DELETE localhost:5080/api/problem/789/io/1
curl -X POST localhost:5080/api/problem/evaluate -F code=789 -F file=@solucion.cs
```

El programa lee de la entrada estándar y escribe en la salida estándar. La comparación ignora CRLF/LF,
los espacios al final de línea y las líneas vacías al final.

### Ejemplo listo para probar

`samples/judge.http` crea el problema 2027-1, sube los casos de `samples/2027-1/` y evalúa `solucion.cs`.
El editor `.http` de Visual Studio no adjunta archivos; con la API en marcha y Node.js instalado, envíalo desde la terminal:

```powershell
cd samples
npx httpyac send judge.http --all
```

También funciona en VS Code con la extensión httpYac. Los `.in`/`.out` se envían con nombre `.txt`, la única
extensión que acepta la API. Repetir la subida agrega casos nuevos; no reemplaza los existentes.

## Configuración

Sección `Judge` de `src/Judge.Api/appsettings.json`: rutas, tiempo (incluye el arranque de .NET), memoria,
tamaño de salida y ejecuciones simultáneas. Del límite de memoria, .NET reserva una parte: el heap
administrado dispone de un 75 %.

## Aislamiento

Cada caso corre en un proceso propio dentro de un AppContainer de Windows y un Job Object: sin red, sin
procesos hijos y con escritura solo en su carpeta temporal (`runs/{id}`), que se borra al terminar. Puede leer
esa carpeta y los archivos de sistema y de programas que Windows expone a todo AppContainer, necesarios para arrancar .NET.

La API no tiene autenticación y el diff revela la salida esperada: no conviene exponerla tal cual a Internet.
