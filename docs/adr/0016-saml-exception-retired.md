# ADR 0016 — Fin de la excepción para la dependencia SAML legacy

- Estado: aceptado
- Fecha: 2026-12-22
- Reemplaza a: [ADR 0012](0012-saml-legacy-dependency.md)

## Contexto

El ADR 0012 permitía en CI dos paquetes deprecados,
`Microsoft.IdentityModel.Tokens.Saml` y `Microsoft.IdentityModel.Xml` 5.2.4,
porque los arrastraba `Sustainsys.Saml2.AspNetCore2` 2.11.0 y no había una
versión más nueva.

El 2026-11-16 Sustainsys publicó cuatro avisos de seguridad que afectan a
`Sustainsys.Saml2` 2.0.0–2.11.0, dos de ellos de severidad alta:

- GHSA-h3wv-rf2m-mh72 (alta): falta de codificación de la salida HTML.
- GHSA-66qr-wxvc-jhg9 (alta): denegación de servicio por falta de validación.
- GHSA-hpv7-q3w8-5hf2 (baja): validación insuficiente de `LogoutRequest`.
- GHSA-pfv2-f8g4-2w95 (baja): validación incorrecta de `RelayState`.

NuGet marcó además la 2.11.0 como deprecada y CI rechazó la dependencia.

## Decisión

Se actualiza a `Sustainsys.Saml2.AspNetCore2` 2.12.0, que corrige los cuatro
avisos y resuelve los paquetes `Microsoft.IdentityModel.*` de SAML en 5.7.0,
que no están deprecados. La lista de excepciones de CI se elimina: cualquier
paquete deprecado del grafo restaurado hace fallar el pipeline.

## Consecuencias

Una deprecación futura detendrá CI aunque el código no haya cambiado. Es lo
buscado: así se descubrió esta. La respuesta es actualizar la dependencia y,
solo si no hay versión corregida, documentar una excepción nueva en otro ADR.
