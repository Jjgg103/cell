// Integrador rígido de Rosenbrock (método de Shampine–Reichelt, "ode23s" de MATLAB):
// orden 2 con estimador de orden 3, L-estable, jacobiano numérico y paso adaptativo.
#pragma once

#include <functional>
#include <string>
#include <vector>

namespace cell {

class DenseLU {
public:
    // Factoriza A (n×n, por filas) con pivoteo parcial. Devuelve false si es singular.
    bool factor(std::vector<double>& a, int n);
    void solve(std::vector<double>& b) const;  // resuelve in situ
private:
    std::vector<double> lu_;
    std::vector<int> piv_;
    int n_ = 0;
};

struct SolverOptions {
    double rtol = 1e-4;
    double atol = 1e-7;      // mM
    double hmin = 1e-10;     // s
    double hmax = 30.0;      // s (limita el paso para que la animación sea suave)
    double negativeTolerance = 1e-6;  // se rechaza un paso que deja concentraciones < −tol
};

struct SolverStats {
    long steps = 0, rejected = 0, rhsEvaluations = 0, jacobians = 0;
};

class RosenbrockSolver {
public:
    using Rhs = std::function<void(const std::vector<double>& y, std::vector<double>& dydt)>;

    RosenbrockSolver(int n, Rhs rhs);

    SolverOptions options;
    // Componentes que pueden ser negativas (p. ej. potenciales) o que no se integran.
    std::vector<char> allowNegative;
    std::vector<char> frozen;

    // Avanza y desde t hasta t+dt; devuelve el número de pasos aceptados (−1 si falla).
    int advance(std::vector<double>& y, double& t, double dt, int maxSteps);
    double lastStep() const { return h_; }
    const SolverStats& stats() const { return stats_; }
    void resetStep() { h_ = 0.0; }
    const std::string& lastError() const { return error_; }

private:
    int n_;
    Rhs rhs_;
    double h_ = 0.0;
    SolverStats stats_;
    std::string error_;
    std::vector<double> f0_, f1_, f2_, k1_, k2_, k3_, ytmp_, ynew_, jac_, w_, scratch_;
    DenseLU lu_;

    void jacobian(const std::vector<double>& y, const std::vector<double>& f0);
    double errorNorm(const std::vector<double>& y, const std::vector<double>& ynew, const std::vector<double>& err) const;
};

}  // namespace cell
