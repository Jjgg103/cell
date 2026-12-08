#!/usr/bin/env bash
# Ejecuta varios escenarios y resume los observables clave (útil para calibrar el modelo).
cd "$(dirname "$0")/.."
CLI=engine/build/cell_cli
for sc in ${@:-alimentado postabsortivo ayuno ejercicio etanol fructosa diabetes_t1 hipoxia desacoplante}; do
  case $sc in ayuno|diabetes_t1) T=14400;; *) T=7200;; esac
  echo "=== $sc ($T s)"
  $CLI --scenario $sc --time $T --report $T --species glc_c,g6p,f26bp,pep,pyr_c,oaa_c,oaa_m,accoa_m,malcoa,palmcoa_c,tag,atp_c,adp_c 2>&1 | sed -n '3p'
  $CLI --scenario $sc --time $T --report $T 2>&1 | grep -E "glucosa|Glucógeno|lactato|alanina|cetónicos|urea|VLDL|O₂|P/O|ATP/ADP|NADH|NADPH|ΔΨ|glucolítico|gluconeog|Krebs|β-ox|palmitato|etanol|^  (pka|phospho|pdh_a|ampk)" | sed 's/  */ /g'
done
