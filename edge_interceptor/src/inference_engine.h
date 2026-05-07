#pragma once
#include "common.h"
#include <string>
#include <vector>

class IInferenceEngine {
public:
    virtual ~IInferenceEngine() = default;
    virtual void Initialize(const std::string& model_path) = 0;
    virtual float PredictAnomalyScore(const TelemetryEvent& event) = 0;
};

class InferenceEngine : public IInferenceEngine {
public:
    InferenceEngine();
    ~InferenceEngine() override;

    void Initialize(const std::string& model_path) override;
    float PredictAnomalyScore(const TelemetryEvent& event) override;

private:
    // Pimpl idiom to hide ONNX Runtime headers from this interface
    class Impl;
    Impl* pImpl;
};
