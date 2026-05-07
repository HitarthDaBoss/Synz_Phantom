#include "inference_engine.h"
#include <onnxruntime_cxx_api.h>
#include <iostream>
#include <stdexcept>

class InferenceEngine::Impl {
public:
    Ort::Env env{ORT_LOGGING_LEVEL_WARNING, "SynzInterceptor"};
    Ort::SessionOptions session_options;
    std::unique_ptr<Ort::Session> session;

    void Initialize(const std::string& model_path) {
        session_options.SetIntraOpNumThreads(1);
        session_options.SetGraphOptimizationLevel(GraphOptimizationLevel::ORT_ENABLE_ALL);

        try {
#ifdef _WIN32
            std::wstring widestr = std::wstring(model_path.begin(), model_path.end());
            const ORTCHAR_T* model_path_ort = widestr.c_str();
#else
            const ORTCHAR_T* model_path_ort = model_path.c_str();
#endif
            session = std::make_unique<Ort::Session>(env, model_path_ort, session_options);
            std::cout << "ONNX model loaded successfully: " << model_path << std::endl;
        } catch (const Ort::Exception& e) {
            std::cerr << "Failed to load ONNX model: " << e.what() << std::endl;
            throw;
        }
    }

    float PredictAnomalyScore(const TelemetryEvent& event) {
        if (!session) return 0.0f;

        Ort::MemoryInfo memory_info = Ort::MemoryInfo::CreateCpu(OrtArenaAllocator, OrtMemTypeDefault);

        std::vector<int64_t> input_shape = {1, 400};
        
        std::vector<float> padded_input(400, 0.0f);
        for(size_t i = 0; i < TELEMETRY_DIM; ++i) {
            padded_input[i] = event.features[i];
        }

        Ort::Value input_tensor = Ort::Value::CreateTensor<float>(
            memory_info, padded_input.data(), 400, input_shape.data(), input_shape.size());

        const char* input_names[] = {"input_tensor"};
        const char* output_names[] = {"anomaly_score"};

        auto output_tensors = session->Run(Ort::RunOptions{nullptr}, input_names, &input_tensor, 1, output_names, 1);

        float* floatarr = output_tensors.front().GetTensorMutableData<float>();
        return floatarr[0];
    }
};

InferenceEngine::InferenceEngine() : pImpl(new Impl()) {}
InferenceEngine::~InferenceEngine() { delete pImpl; }

void InferenceEngine::Initialize(const std::string& model_path) {
    pImpl->Initialize(model_path);
}

float InferenceEngine::PredictAnomalyScore(const TelemetryEvent& event) {
    return pImpl->PredictAnomalyScore(event);
}
