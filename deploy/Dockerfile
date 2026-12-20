FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY . .
ARG PROJECT
RUN dotnet publish "$PROJECT" -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /out .
ARG DLL
ENV ENTRY_DLL=$DLL
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT exec dotnet "$ENTRY_DLL"
