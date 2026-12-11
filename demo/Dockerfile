# Build context is the repository root:  docker build -f demo/Dockerfile --build-arg PROJECT=Calc.Silo .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /repo
COPY . .
RUN dotnet publish demo/${PROJECT}/${PROJECT}.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG PROJECT
ENV PROJECT_DLL=${PROJECT}.dll
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["sh", "-c", "exec dotnet $PROJECT_DLL"]
