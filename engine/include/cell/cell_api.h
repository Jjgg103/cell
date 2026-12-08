/* API C del motor bioquímico del hepatocito (libcellengine).
 * Pensada para P/Invoke desde C# (Unity), ctypes o cualquier FFI.
 * Todas las concentraciones en mM, tiempo en s, flujos en mM/s, ΔG en kJ/mol.
 * Las cadenas devueltas pertenecen al motor y son válidas hasta la siguiente llamada
 * sobre el mismo manejador. Un manejador no debe usarse desde dos hilos a la vez. */
#ifndef CELL_API_H
#define CELL_API_H

#if defined(CELL_STATIC_BUILD)
#  define CELL_API
#elif defined(_WIN32)
#  if defined(CELL_BUILDING_DLL)
#    define CELL_API __declspec(dllexport)
#  else
#    define CELL_API __declspec(dllimport)
#  endif
#else
#  define CELL_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef void* cell_handle;

CELL_API const char* cell_version(void);
CELL_API const char* cell_last_error(void);  /* último error del hilo */

/* Crea un simulador a partir del archivo JSON del modelo (data/hepatocyte.json). */
CELL_API cell_handle cell_create(const char* model_path);
/* Igual, a partir del texto JSON. */
CELL_API cell_handle cell_create_from_string(const char* model_json);
CELL_API void cell_destroy(cell_handle h);

/* Estructura del modelo en JSON (especies, reacciones, rutas, escenarios, observables). */
CELL_API const char* cell_describe(cell_handle h);

CELL_API int cell_species_count(cell_handle h);
CELL_API int cell_reaction_count(cell_handle h);
CELL_API int cell_observable_count(cell_handle h);
CELL_API int cell_signal_count(cell_handle h);

CELL_API void cell_reset(cell_handle h);
CELL_API double cell_time(cell_handle h);
/* Avanza dt segundos simulados con a lo sumo max_steps pasos; devuelve los pasos o −1. */
CELL_API int cell_advance(cell_handle h, double dt, int max_steps);

/* Copian n valores en out; devuelven el número copiado. */
CELL_API int cell_get_concentrations(cell_handle h, double* out, int n);
CELL_API int cell_get_fluxes(cell_handle h, double* out, int n);
CELL_API int cell_get_delta_g(cell_handle h, double* out, int n);
CELL_API int cell_get_signals(cell_handle h, double* out, int n);
CELL_API int cell_get_observables(cell_handle h, double* out, int n);
CELL_API int cell_set_concentrations(cell_handle h, const double* values, int n);

/* Devuelven 1 si tuvieron éxito, 0 si no (ver cell_last_error). */
CELL_API int cell_set_concentration(cell_handle h, const char* species_id, double value);
CELL_API int cell_set_parameter(cell_handle h, const char* parameter_id, double value);
CELL_API double cell_get_parameter(cell_handle h, const char* parameter_id);
/* Factor de actividad de una enzima por id de reacción o por gen (0 = deficiencia total). */
CELL_API int cell_set_enzyme_factor(cell_handle h, const char* reaction_or_gene, double factor);
CELL_API double cell_get_enzyme_factor(cell_handle h, int reaction_index);
CELL_API int cell_apply_scenario(cell_handle h, const char* scenario_id);

/* Coeficiente de control de flujo C^J_E = d ln J / d ln E (análisis de control metabólico). */
CELL_API double cell_flux_control(cell_handle h, int target_reaction, int enzyme_reaction, double settle_time);

#ifdef __cplusplus
}
#endif

#endif /* CELL_API_H */
