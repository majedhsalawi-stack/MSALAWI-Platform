# MSALAWI Platform

Saudi enterprise operating platform for the nonprofit sector.

## Technology baseline
- Backend: .NET 10 / ASP.NET Core
- Frontend: React + TypeScript + Vite
- Database: PostgreSQL
- Containers: Docker Compose

## Quick start

### Backend
```bash
dotnet restore MSALAWI.Platform.slnx
dotnet build MSALAWI.Platform.slnx --configuration Release
dotnet test MSALAWI.Platform.slnx --configuration Release
export ConnectionStrings__MSALAWI='Host=localhost;Port=5432;Database=msalawi;Username=YOUR_LOCAL_USER;Password=YOUR_LOCAL_PASSWORD'
dotnet run --project source/Presentation/Api/MSALAWI.Presentation.Api.csproj
```

### Frontend
```bash
cd source/Presentation/Web
npm ci
npm run build
npm run dev
```

### Full local stack (synthetic development data only)
```bash
docker compose -f deployment/docker-compose.yml up --build
```

The legacy local stack binds its published database and API ports to loopback only. Its development credentials are not production credentials. Authentication and writes remain disabled. See `docs/ARCHITECTURE-SECURITY-GATES.md` and `docs/PILOT-GATEWAY.md` before any pilot activation.
