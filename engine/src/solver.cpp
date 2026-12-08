#include "cell/solver.hpp"

#include <algorithm>
#include <cmath>
#include <string>
#include <cstdio>
#include <cstdlib>

namespace cell {

bool DenseLU::factor(std::vector<double>& a, int n) {
    n_ = n;
    lu_.swap(a);
    piv_.resize(n);
    for (int k = 0; k < n; ++k) {
        int p = k;
        double best = std::fabs(lu_[k * n + k]);
        for (int i = k + 1; i < n; ++i) {
            double v = std::fabs(lu_[i * n + k]);
            if (v > best) { best = v; p = i; }
        }
        piv_[k] = p;
        if (best == 0.0) return false;
        if (p != k)
            for (int j = 0; j < n; ++j) std::swap(lu_[k * n + j], lu_[p * n + j]);
        double inv = 1.0 / lu_[k * n + k];
        for (int i = k + 1; i < n; ++i) {
            double f = lu_[i * n + k] * inv;
            lu_[i * n + k] = f;
            if (f == 0.0) continue;
            double* ri = &lu_[i * n];
            const double* rk = &lu_[k * n];
            for (int j = k + 1; j < n; ++j) ri[j] -= f * rk[j];
        }
    }
    return true;
}

void DenseLU::solve(std::vector<double>& b) const {
    const int n = n_;
    // Las filas se intercambiaron completas durante la factorización (P·A = L·U):
    // primero se aplica toda la permutación y después la sustitución hacia adelante.
    for (int k = 0; k < n; ++k)
        if (piv_[k] != k) std::swap(b[k], b[piv_[k]]);
    for (int k = 0; k < n; ++k) {
        double bk = b[k];
        if (bk != 0.0)
            for (int i = k + 1; i < n; ++i) b[i] -= lu_[i * n + k] * bk;
    }
    for (int i = n - 1; i >= 0; --i) {
        double s = b[i];
        const double* ri = &lu_[i * n];
        for (int j = i + 1; j < n; ++j) s -= ri[j] * b[j];
        b[i] = s / ri[i];
    }
}

RosenbrockSolver::RosenbrockSolver(int n, Rhs rhs)
    : allowNegative(n, 0), frozen(n, 0), n_(n), rhs_(std::move(rhs)),
      f0_(n), f1_(n), f2_(n), k1_(n), k2_(n), k3_(n), ytmp_(n), ynew_(n),
      jac_(size_t(n) * n), w_(size_t(n) * n), scratch_(n) {}

void RosenbrockSolver::jacobian(const std::vector<double>& y, const std::vector<double>& f0) {
    // Diferencias finitas hacia adelante, columna por columna
    ytmp_ = y;
    for (int j = 0; j < n_; ++j) {
        if (frozen[j]) {
            for (int i = 0; i < n_; ++i) jac_[size_t(i) * n_ + j] = 0.0;
            continue;
        }
        double yj = y[j];
        // Diferencias centrales (error O(δ²)) salvo cerca de cero, donde se usa una diferencia hacia adelante
        double dj = 6e-6 * std::max(std::fabs(yj), 1e-6);
        bool central = allowNegative[j] || yj - dj > 0.0;
        ytmp_[j] = yj + dj;
        rhs_(ytmp_, scratch_);
        ++stats_.rhsEvaluations;
        if (central) {
            ytmp_[j] = yj - dj;
            rhs_(ytmp_, k3_);
            ++stats_.rhsEvaluations;
            double inv = 0.5 / dj;
            for (int i = 0; i < n_; ++i) jac_[size_t(i) * n_ + j] = (scratch_[i] - k3_[i]) * inv;
        } else {
            double inv = 1.0 / dj;
            for (int i = 0; i < n_; ++i) jac_[size_t(i) * n_ + j] = (scratch_[i] - f0[i]) * inv;
        }
        ytmp_[j] = yj;
    }
    ++stats_.jacobians;
}

double RosenbrockSolver::errorNorm(const std::vector<double>& y, const std::vector<double>& ynew,
                                   const std::vector<double>& err) const {
    double m = 0.0;
    for (int i = 0; i < n_; ++i) {
        if (frozen[i]) continue;
        double sc = options.atol + options.rtol * std::max(std::fabs(y[i]), std::fabs(ynew[i]));
        m = std::max(m, std::fabs(err[i]) / sc);
    }
    return m;
}

int RosenbrockSolver::advance(std::vector<double>& y, double& t, double dt, int maxSteps) {
    static const bool debug = std::getenv("CELL_DEBUG") != nullptr;
    const double d = 1.0 / (2.0 + std::sqrt(2.0));
    const double e32 = 6.0 + std::sqrt(2.0);
    const double tEnd = t + dt;
    int accepted = 0;

    rhs_(y, f0_);
    ++stats_.rhsEvaluations;
    if (h_ <= 0.0) {
        // Paso inicial a partir de la escala de las derivadas
        double r = 0.0;
        for (int i = 0; i < n_; ++i) {
            if (frozen[i]) continue;
            double sc = options.atol + options.rtol * std::fabs(y[i]);
            r = std::max(r, std::fabs(f0_[i]) / sc);
        }
        h_ = r > 0 ? 0.8 * std::pow(options.rtol, 1.0 / 3.0) / r : 1e-3;
        h_ = std::clamp(h_, options.hmin, options.hmax);
    }

    bool needJac = true;
    while (t < tEnd - 1e-12 * std::max(1.0, std::fabs(tEnd))) {
        if (accepted >= maxSteps) break;
        double h = std::min({h_, options.hmax, tEnd - t});
        if (needJac) { jacobian(y, f0_); needJac = false; }

        // W = I − h·d·J
        for (int i = 0; i < n_; ++i)
            for (int j = 0; j < n_; ++j)
                w_[size_t(i) * n_ + j] = (i == j ? 1.0 : 0.0) - h * d * jac_[size_t(i) * n_ + j];
        std::vector<double> wcopy = w_;
        if (!lu_.factor(wcopy, n_)) {
            h_ = h * 0.25;
            ++stats_.rejected;
            if (h_ < options.hmin) { error_ = "matriz de iteración singular"; return -1; }
            continue;
        }

        // k1 = W⁻¹ f0
        k1_ = f0_;
        for (int i = 0; i < n_; ++i) if (frozen[i]) k1_[i] = 0.0;
        lu_.solve(k1_);
        // f1 = f(y + h/2 k1);  k2 = W⁻¹(f1 − k1) + k1
        for (int i = 0; i < n_; ++i) ytmp_[i] = y[i] + 0.5 * h * k1_[i];
        rhs_(ytmp_, f1_);
        for (int i = 0; i < n_; ++i) k2_[i] = frozen[i] ? 0.0 : f1_[i] - k1_[i];
        lu_.solve(k2_);
        for (int i = 0; i < n_; ++i) k2_[i] += k1_[i];
        for (int i = 0; i < n_; ++i) ynew_[i] = y[i] + h * k2_[i];
        // f2 = f(ynew);  k3 = W⁻¹(f2 − e32 (k2 − f1) − 2 (k1 − f0))
        rhs_(ynew_, f2_);
        stats_.rhsEvaluations += 2;
        for (int i = 0; i < n_; ++i)
            k3_[i] = frozen[i] ? 0.0 : f2_[i] - e32 * (k2_[i] - f1_[i]) - 2.0 * (k1_[i] - f0_[i]);
        lu_.solve(k3_);
        // error ≈ h/6 (k1 − 2 k2 + k3)
        for (int i = 0; i < n_; ++i) scratch_[i] = h / 6.0 * (k1_[i] - 2.0 * k2_[i] + k3_[i]);
        double err = errorNorm(y, ynew_, scratch_);

        bool negative = false;
        bool finite = true;
        int negIdx = -1;
        for (int i = 0; i < n_; ++i) {
            if (!std::isfinite(ynew_[i])) { finite = false; break; }
            if (!allowNegative[i] && ynew_[i] < -options.negativeTolerance) { negative = true; negIdx = i; }
        }
        if (debug) {
            int worst = 0; double wv = 0;
            for (int i = 0; i < n_; ++i) {
                if (frozen[i]) continue;
                double sc = options.atol + options.rtol * std::max(std::fabs(y[i]), std::fabs(ynew_[i]));
                double e = std::fabs(scratch_[i]) / sc;
                if (e > wv) { wv = e; worst = i; }
            }
            std::fprintf(stderr, "t=%.4g h=%.3g err=%.3g worst=%d neg=%d y=%.6g ynew=%.6g k1=%.4g k2=%.4g k3=%.4g\n", t, h, err, worst, negIdx, y[worst], ynew_[worst], k1_[worst], k2_[worst], k3_[worst]);
        }

        if (finite && err <= 1.0 && !negative) {
            t += h;
            bool clamped = false;
            for (int i = 0; i < n_; ++i) {
                double v = ynew_[i];
                if (!allowNegative[i] && v < 0.0) { v = 0.0; clamped = true; }
                y[i] = v;
            }
            f0_ = f2_;
            if (clamped) { rhs_(y, f0_); ++stats_.rhsEvaluations; }
            ++accepted;
            ++stats_.steps;
            needJac = true;
            double fac = err > 0 ? 0.9 * std::pow(err, -1.0 / 3.0) : 5.0;
            h_ = std::clamp(h * std::min(5.0, std::max(0.2, fac)), options.hmin, options.hmax);
        } else {
            ++stats_.rejected;
            double fac = (finite && !negative && err > 0) ? std::max(0.1, 0.9 * std::pow(err, -1.0 / 3.0)) : 0.25;
            h_ = h * std::min(0.5, fac);
            if (h_ < options.hmin) {
                error_ = "el paso de integración es menor que el mínimo (sistema mal condicionado)";
                return -1;
            }
        }
    }
    return accepted;
}

}  // namespace cell
