/**
 * 此文件由 generate-api-types.mjs 自动生成，请勿手动编辑。
 * 源：contracts/generated/openapi.json
 * 生成基线：由 tracked OpenAPI artifact 确定（输出不包含 wall-clock timestamp）。
 * 说明：此处仅保留 OpenAPI 描述的 DTO 形状；手写 Zod 投影位于 src/contracts/schemas.ts，
 *       作为运行时 Schema 验证层继续保留。两份定义之间的漂移由 check-contract-drift.mjs 检测。
 */

// Generator: openapi-typescript+flat-schema-aliases
// Schemas: 175

export type paths = {
  '/api/v1/materials': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          kind?: string
          status?: string
          search?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['MaterialPageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/materials/{id}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          id: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['MaterialDetailResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/materials/{id}/recipe-usages': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
        }
        header?: never
        path: {
          id: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['MaterialRecipeUsagePageResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/pallets': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          area?: string
          status?: string
          search?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['PalletPageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/pallets/{id}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          id: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['PalletResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/system/capabilities': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['CapabilityOverviewResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/recipes': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          lifecycle?: string
          search?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['RecipeVersionPageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/recipes/layout-candidates': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query: {
          packagingMaterialId: string
          gapMm?: number | string
          labelFace?: string
          targetBoxesPerLayer?: number | string
          allowFallback?: boolean
          enforceOutwardLabels?: boolean
          layerRuleKind?: components['schemas']['LayerRuleKind']
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['AutoLayoutResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/recipes/{recipeVersionId}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          recipeVersionId: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['RecipeVersionResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/system/configs': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          group?: string
          search?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['SystemConfigsResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/system/deployment-settings': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DeploymentSettingsResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/system/dict-types': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          keyword?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DictTypesResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/system/dicts/{typeCode}/snapshot': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          typeCode: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DictSnapshotResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/health/version': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/security/antiforgery': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['AntiforgeryTokenResponse']
          }
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/auth/login': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody: {
        content: {
          'application/json': components['schemas']['LoginRequest']
        }
      }
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['LoginResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Locked */
        423: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/auth/logout': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description No Content */
        204: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/auth/change-password': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody: {
        content: {
          'application/json': components['schemas']['ChangePasswordRequest']
        }
      }
      responses: {
        /** @description No Content */
        204: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/auth/lock': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description No Content */
        204: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/auth/unlock': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody: {
        content: {
          'application/json': components['schemas']['UnlockWorkstationRequest']
        }
      }
      responses: {
        /** @description No Content */
        204: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Conflict */
        409: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Locked */
        423: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/auth/reauthenticate': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody: {
        content: {
          'application/json': components['schemas']['ReauthenticateRequest']
        }
      }
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['ReauthenticateResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Locked */
        423: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/bootstrap': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['BootstrapResponse']
          }
        }
        /** @description Internal Server Error */
        500: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/runtime/snapshot': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['RuntimeSnapshotResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/alarms/history': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['AlarmProjectionResponse'][]
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/commands/{commandType}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path: {
          commandType: string
        }
        cookie?: never
      }
      requestBody: {
        content: {
          'application/json': components['schemas']['CommandRequest']
        }
      }
      responses: {
        /** @description Accepted */
        202: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['CommandAcceptedResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Conflict */
        409: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
        /** @description Service Unavailable */
        503: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/commands/{commandId}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          commandId: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['CommandStatusResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['ProblemDetails']
          }
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/audit/commands': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['CommandAuditPageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/observability/runtime': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['ObservabilityResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/devices': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          deviceType?: string
          protocol?: string
          search?: string
          keyword?: string
          enabled?: boolean
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DeviceLedgerPageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/devices/profiles': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DeviceProfilesResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/devices/{deviceId}/diagnostics': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          deviceId: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DeviceDiagnosticsResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/devices/{deviceId}/telemetry': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          deviceId: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DeviceTelemetryResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/devices/probe': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get?: never
    put?: never
    post: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody: {
        content: {
          'application/json': components['schemas']['DeviceConnectionProbeRequest']
        }
      }
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['DeviceConnectionProbeResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/batches': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          status?: string
          search?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['BatchPageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/batches/{batchId}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          batchId: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['BatchResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/pallet-stations': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['PalletStationPageResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/pallet-stations/{palletStationId}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          palletStationId: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['PalletStationResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/box-flows': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          stage?: string
          search?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['BoxFlowPageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/box-flows/in-flight': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['InFlightLabelsResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/box-flows/{barcode}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          barcode: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['BoxFlowResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/labels/in-flight': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['InFlightLabelsResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/recovery-cases': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: {
          page?: number | string
          pageSize?: number | string
          status?: string
          search?: string
        }
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['RecoveryCasePageResponse']
          }
        }
        /** @description Bad Request */
        400: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/problem+json': components['schemas']['HttpValidationProblemDetails']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/control-lease': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['ControlLeaseStateResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/trace/{barcode}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          barcode: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['TraceDetailResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/system/users': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['SystemUsersResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/system/roles': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['SystemRolesResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/calibration': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path?: never
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['CalibrationSnapshotResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/calibration/stations/{stationId}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          stationId: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['PalletStationCalibrationResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
  '/api/v1/calibration/pick-points/{area}': {
    parameters: {
      query?: never
      header?: never
      path?: never
      cookie?: never
    }
    get: {
      parameters: {
        query?: never
        header?: never
        path: {
          area: string
        }
        cookie?: never
      }
      requestBody?: never
      responses: {
        /** @description OK */
        200: {
          headers: {
            [name: string]: unknown
          }
          content: {
            'application/json': components['schemas']['PickPointCalibrationResponse']
          }
        }
        /** @description Unauthorized */
        401: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Forbidden */
        403: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
        /** @description Not Found */
        404: {
          headers: {
            [name: string]: unknown
          }
          content?: never
        }
      }
    }
    put?: never
    post?: never
    delete?: never
    options?: never
    head?: never
    patch?: never
    trace?: never
  }
}
export type webhooks = Record<string, never>
export type components = {
  schemas: {
    AlarmAcknowledgePayload: {
      alarmId: string
    }
    AlarmProjectionResponse: {
      alarmId: string
      severity: string
      code: string
      message: string
      source: string
      /** Format: date-time */
      raisedAt: string
      acknowledged: boolean
      /** Format: int64 */
      version: number | string
      /** @default Active */
      state: string
      /** Format: date-time */
      acknowledgedAt?: null | string
      acknowledgedBy?: null | string
      /** Format: date-time */
      resetAt?: null | string
      resetBy?: null | string
    }
    AlarmResetPayload: {
      alarmId: string
    }
    AntiforgeryTokenResponse: {
      headerName: string
      requestToken: string
    }
    AutoLayoutCandidateResponse: {
      key: string
      /** Format: int32 */
      boxCount: number | string
      placements: components['schemas']['BoxPlacementResponse'][]
      displayName?: null | string
      topologyFamily?: null | string
      /** Format: double */
      areaUtilizationRatio?: null | number | string
      /** Format: double */
      centerOfMassOffsetMm?: null | number | string
      diagnostics?: null | string[]
      alternatePlacements?: null | components['schemas']['BoxPlacementResponse'][]
      /** Format: double */
      interlockingRatio?: null | number | string
      interlockingDescription?: null | string
    }
    AutoLayoutResponse: {
      /** Format: uuid */
      packagingMaterialId: string
      /** Format: int64 */
      packagingMaterialVersion: number | string
      candidates: components['schemas']['AutoLayoutCandidateResponse'][]
    }
    BatchCompletePayload: {
      /** Format: uuid */
      batchId: string
    }
    BatchCreatePayload: {
      code: string
      /** Format: uuid */
      recipeVersionId: string
      /** Format: int32 */
      plannedQuantity: number | string
      source: string
    }
    BatchPageResponse: {
      items: components['schemas']['BatchSummaryResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    BatchResponse: {
      /** Format: uuid */
      batchId: string
      code: string
      recipe: components['schemas']['RecipeProductionSnapshotResponse']
      /** Format: int32 */
      plannedQuantity: number | string
      /** Format: int32 */
      actualQuantity: number | string
      source: string
      status: components['schemas']['BatchStatus']
      createdBy: string
      startedBy: null | string
      completedBy: null | string
      completionReason: null | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      startedAt: null | string
      /** Format: date-time */
      completedAt: null | string
    }
    BatchStartPayload: {
      /** Format: uuid */
      batchId: string
    }
    /** @enum {unknown} */
    BatchStatus: 'Planned' | 'Active' | 'Completed' | 'Cancelled'
    BatchSummaryResponse: {
      /** Format: uuid */
      batchId: string
      code: string
      recipe: components['schemas']['RecipeProductionSnapshotResponse']
      /** Format: int32 */
      plannedQuantity: number | string
      /** Format: int32 */
      actualQuantity: number | string
      source: string
      status: components['schemas']['BatchStatus']
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      startedAt: null | string
      /** Format: date-time */
      completedAt: null | string
    }
    BootstrapResponse: {
      apiContractVersion: string
      realtimeContractVersion: string
      serverReleaseId: string
      hmiReleaseId: string
      schemaVersions: components['schemas']['SchemaVersionsResponse']
      serverEpoch: string
      runtimeState: string
      serviceReady: boolean
      operationalReady: boolean
      operationalDisabledReasons: string[]
      currentUser: null | components['schemas']['CurrentUserResponse']
      /** Format: date-time */
      serverTime: string
    }
    /** @enum {unknown} */
    BoxFlowBlockReason:
      | 'WeightEvidenceInvalid'
      | 'WeightPolicyUnconfigured'
      | 'WeightBaselineMissing'
      | 'ScaleResultUnknown'
      | 'CompletionConflict'
      | 'RouteIdentityMismatch'
      | 'RouteReadFailed'
      | 'RoutePolicyUnconfigured'
      | 'RouteDomainUnavailable'
      | 'RouteCompletionConflict'
      | 'PickIdentityMismatch'
      | 'RobotBusy'
      | 'PickFailed'
      | 'PlaceTargetUnavailable'
      | 'PlaceFailed'
      | null
    BoxFlowPageResponse: {
      items: components['schemas']['BoxFlowResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    BoxFlowResponse: {
      barcode: string
      /** Format: uuid */
      batchId: null | string
      /** Format: uuid */
      recipeVersionId: string
      recipeCode: string
      stage: components['schemas']['BoxFlowStage']
      /** Format: int64 */
      version: number | string
      /** Format: int64 */
      qrReqSeq: number | string
      /** Format: int64 */
      qrResultSeq: null | number | string
      /** Format: int64 */
      scaleReqSeq: null | number | string
      /** Format: int64 */
      weightResultSeq: null | number | string
      /** Format: int64 */
      routingReqSeq: null | number | string
      route: null | components['schemas']['PalletRoute']
      routingPolicyVersion: null | string
      /** Format: int64 */
      routeResultSeq: null | number | string
      /** Format: date-time */
      routedAt: null | string
      /** Format: double */
      weightKg: null | number | string
      weightUnit: null | string
      weightQuality: null | string
      weightFreshness: null | string
      weightStable: boolean
      /** Format: date-time */
      weightObservedAt: null | string
      /** Format: double */
      nominalPackedUnitWeightKg: null | number | string
      /** Format: double */
      deviationKg: null | number | string
      /** Format: double */
      deviationPercent: null | number | string
      verdict: null | components['schemas']['WeightVerdict']
      judgmentReason: null | string
      policyVersion: null | string
      blockedReason: null | components['schemas']['BoxFlowBlockReason']
      blockDetail: null | string
      /** Format: date-time */
      identifiedAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      endedAt: null | string
      /** Format: double */
      grossWeightKg?: null | number | string
      /** Format: double */
      netWeightKg?: null | number | string
      /** @default Bound */
      materialBindingStatus: string
    }
    /** @enum {unknown} */
    BoxFlowStage:
      | 'Identified'
      | 'Weighing'
      | 'Judged'
      | 'Weighed'
      | 'RejectedNg'
      | 'Routing'
      | 'RouteCommitted'
      | 'Routed'
      | 'Picking'
      | 'HeldByRobot'
      | 'Placing'
      | 'Placed'
      | 'Blocked'
    BoxPlacementResponse: {
      /** Format: uuid */
      placementId: string
      /** Format: int32 */
      sequence: number | string
      /** Format: double */
      xMm: number | string
      /** Format: double */
      yMm: number | string
      rotation: components['schemas']['BoxRotation']
      labelFace: string
    }
    /** @enum {unknown} */
    BoxRotation: 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
    CalibrationSavePayload: {
      /** @enum {unknown} */
      targetType: 'Station' | 'PickPoint'
      targetId: string
      /** Format: double */
      x: number | string
      /** Format: double */
      y: number | string
      /** Format: double */
      z: number | string
      /** Format: double */
      r: number | string
      notes?: null | string
    }
    CalibrationSnapshotResponse: {
      stations: components['schemas']['PalletStationCalibrationResponse'][]
      pickPoints: components['schemas']['PickPointCalibrationResponse'][]
      /** Format: date-time */
      timestamp: string
    }
    CapabilityActivatePayload: {
      /** Format: uuid */
      profileId: string
    }
    CapabilityImpactResponse: {
      /** Format: int32 */
      affectedPackagingMaterialCount: number | string
      /** Format: int32 */
      affectedPublishedRecipeCount: number | string
      recipeEligibilityIntegrationAvailable: boolean
      disabledReasons: string[]
    }
    /** @enum {unknown} */
    CapabilityLifecycle: 'Draft' | 'Active' | 'Superseded'
    CapabilityOverviewResponse: {
      activeMechanical: null | components['schemas']['CapabilityProfileResponse']
      activeOperational: null | components['schemas']['CapabilityProfileResponse']
      profiles: components['schemas']['CapabilityProfileResponse'][]
      impact: components['schemas']['CapabilityImpactResponse']
    }
    CapabilityProfileResponse: {
      /** Format: uuid */
      id: string
      /** Format: int64 */
      version: number | string
      scope: components['schemas']['CapabilityScope']
      /** Format: int64 */
      revision: number | string
      dimensionPolicy: components['schemas']['DimensionPolicy']
      lengthMm: components['schemas']['CapabilityRangeResponse']
      widthMm: components['schemas']['CapabilityRangeResponse']
      heightMm: components['schemas']['CapabilityRangeResponse']
      lifecycle: components['schemas']['CapabilityLifecycle']
      /** Format: uuid */
      basedOnProfileId: null | string
      /** Format: int64 */
      basedOnVersion: null | number | string
      reason: string
      createdBy: string
      activatedBy: null | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      activatedAt: null | string
      /** Format: date-time */
      supersededAt: null | string
    }
    CapabilityRangeResponse: {
      /** Format: double */
      minimum: number | string
      /** Format: double */
      maximum: number | string
    }
    CapabilityRevisionSnapshotResponse: {
      /** Format: uuid */
      profileId: string
      /** Format: int64 */
      revision: number | string
      /** Format: int64 */
      version: number | string
      dimensionPolicy: string
      /** Format: double */
      minLengthMm: number | string
      /** Format: double */
      maxLengthMm: number | string
      /** Format: double */
      minWidthMm: number | string
      /** Format: double */
      maxWidthMm: number | string
      /** Format: double */
      minHeightMm: number | string
      /** Format: double */
      maxHeightMm: number | string
    }
    CapabilitySaveDraftPayload: {
      /** Format: uuid */
      profileId: null | string
      /** @enum {unknown} */
      scope: 'Mechanical' | 'Operational'
      /** @enum {unknown} */
      dimensionPolicy: 'NormalizedHorizontalSides' | 'AxisLocked'
      /** Format: double */
      minLengthMm: number | string
      /** Format: double */
      maxLengthMm: number | string
      /** Format: double */
      minWidthMm: number | string
      /** Format: double */
      maxWidthMm: number | string
      /** Format: double */
      minHeightMm: number | string
      /** Format: double */
      maxHeightMm: number | string
    }
    /** @enum {unknown} */
    CapabilityScope: 'Mechanical' | 'Operational'
    ChangePasswordRequest: {
      currentPassword: string
      newPassword: string
    }
    CommandAcceptedResponse: {
      /** Format: uuid */
      commandId: string
      correlationId: string
      currentState: components['schemas']['CommandState']
      /** Format: date-time */
      acceptedAt: string
      /** Format: int64 */
      version: number | string
      duplicate: boolean
    }
    CommandAuditItemResponse: {
      /** Format: uuid */
      commandId: string
      commandType: string
      state: components['schemas']['CommandState']
      actorUserId: string
      reason: null | string
      /** Format: int64 */
      expectedVersion: null | number | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      correlationId: string
      failureCode: null | string
    }
    CommandAuditPageResponse: {
      items: components['schemas']['CommandAuditItemResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    CommandProjectionResponse: {
      commandId: string
      commandType: string
      state: string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      updatedAt: string
      correlationId: string
      failureCode: null | string
      failureDetail: null | string
    }
    CommandRequest: {
      /** Format: uuid */
      commandId: string
      /** Format: int64 */
      expectedVersion: null | number | string
      reason: null | string
      /** Format: date-time */
      clientTimestamp: string
      payload: components['schemas']['JsonElement']
    }
    /** @enum {unknown} */
    CommandState:
      | 'Requested'
      | 'Validating'
      | 'Accepted'
      | 'Executing'
      | 'Completed'
      | 'Rejected'
      | 'Failed'
      | 'TimedOut'
      | 'Cancelled'
      | 'Unknown'
    CommandStatusResponse: {
      /** Format: uuid */
      commandId: string
      commandType: string
      state: components['schemas']['CommandState']
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      correlationId: string
      failureCode: null | string
      failureDetail: null | string
    }
    ControlLeaseSnapshot: {
      /** Format: uuid */
      leaseId: string
      target: string
      ownerUserId: string
      status: components['schemas']['ControlLeaseStatus']
      /** Format: date-time */
      lastHeartbeatAt: string
      /** Format: date-time */
      endedAt: null | string
      /** Format: int64 */
      version: number | string
    }
    ControlLeaseStateResponse: {
      lease: null | components['schemas']['ControlLeaseSnapshot']
      remoteControlEnabled: boolean
      /** Format: int32 */
      heartbeatTimeoutSeconds: number | string
      /** Format: date-time */
      generatedAt: string
    }
    /** @enum {unknown} */
    ControlLeaseStatus: 'Held' | 'Released' | 'Expired' | 'TakenOver'
    CurrentUserResponse: {
      userId: string
      userName: string
      displayName: string
      roles: string[]
      permissions: string[]
      requiresPasswordChange: boolean
      sessionLocked: boolean
      /** Format: date-time */
      sessionExpiresAt: null | string
      /** Format: date-time */
      recentReauthenticationUntil: null | string
    }
    /** @enum {unknown} */
    DataQuality: 'Unknown' | 'Good' | 'Uncertain' | 'Bad' | 'Stale'
    DeploymentSettingConstraint: {
      key: string
      value: string
    }
    DeploymentSettingsResponse: {
      transportMode: string
      /** Format: int32 */
      sessionLifetimeMinutesDefault: number | string
      /** Format: int32 */
      runtimeQueueCapacity: number | string
      /** Format: int32 */
      executionQueueCapacity: number | string
      /** Format: int32 */
      outboxBatchSize: number | string
      /** Format: int32 */
      outboxPollIntervalMilliseconds: number | string
      /** Format: int32 */
      communicationDefaultTimeoutMs: number | string
      /** Format: int32 */
      communicationReconnectMinMs: number | string
      /** Format: int32 */
      communicationReconnectMaxMs: number | string
      /** Format: int32 */
      persistenceBusyTimeoutSeconds: number | string
      serverReleaseId: string
      hmiReleaseId: string
      apiContractVersion: string
      realtimeContractVersion: string
      siteConstraints: components['schemas']['DeploymentSettingConstraint'][]
    }
    DeviceAcknowledgePlcDialogPayload: {
      /** @default Upper */
      area: string
      /** @default true */
      confirmed: boolean
      reason?: null | string
    }
    DeviceCalibratePayload: {
      /** @default Robot1 */
      robotId: null | string
      targetStationId?: null | string
      /** Format: double */
      taughtX?: null | number | string
      /** Format: double */
      taughtY?: null | number | string
      /** Format: double */
      taughtZ?: null | number | string
      /** Format: double */
      taughtR?: null | number | string
      reason?: null | string
    }
    DeviceConnectionProbeRequest: {
      protocol: string
      host: string
      /** Format: int32 */
      port: number | string
      endpointUrl?: null | string
      /**
       * Format: int32
       * @default 3000
       */
      timeoutMs: number | string
    }
    DeviceConnectionProbeResponse: {
      success: boolean
      /** Format: int32 */
      latencyMs: number | string
      message: string
      details?: null | string
    }
    DeviceDiagnosticsResponse: {
      deviceId: string
      name: string
      deviceType: string
      protocol: string
      /** Format: int32 */
      activeRevision: null | number | string
      configurationSha256: null | string
      runtimeState: string
      quality: components['schemas']['DataQuality']
      freshness: components['schemas']['FreshnessState']
      connected: boolean
      /** Format: int32 */
      reconnectCount: number | string
      /** Format: int32 */
      consecutiveFailures: number | string
      /** Format: date-time */
      lastHeartbeatUtc: null | string
      /** Format: double */
      latencyMs: number | string
      lastError: null | string
      isSuspended: boolean
      latestWriteAudits: components['schemas']['DeviceWriteAuditItem'][]
    }
    DeviceHealthResponse: {
      deviceId: string
      runtimeState: string
      quality: components['schemas']['DataQuality']
      freshness: components['schemas']['FreshnessState']
      /** Format: date-time */
      sourceTimestamp: null | string
      /** Format: date-time */
      receivedAt: null | string
      /** Format: int64 */
      connectionEpoch: number | string
      /** Format: int64 */
      version: number | string
      disabledReason: null | string
    }
    DeviceHomePayload: {
      /** @default Robot1 */
      robotId: string
      /**
       * Format: double
       * @default 850
       */
      safeHeightZ: number | string
    }
    DeviceLedgerActivatePayload: {
      deviceId: string
    }
    /** @enum {unknown} */
    DeviceLedgerCriticality: 'Normal' | 'Critical'
    DeviceLedgerItem: {
      deviceId: string
      name: string
      deviceType: string
      deviceProfile: string
      protocol: string
      connectionProfile: string
      bindingProfile: string
      timingProfile: string
      enabled: boolean
      criticality: components['schemas']['DeviceLedgerCriticality']
      /** Format: int32 */
      revision: number | string
      /** Format: int32 */
      activeRevision: null | number | string
      configurationSha256: null | string
      activationPhase: string
      /** Format: date-time */
      createdAtUtc: string
      /** Format: date-time */
      updatedAtUtc: string
    }
    DeviceLedgerPageResponse: {
      items: components['schemas']['DeviceLedgerItem'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    DeviceLedgerSavePayload: {
      deviceId: string
      name: string
      deviceType: string
      deviceProfile: string
      protocol: string
      connectionProfile: unknown
      bindingProfile: unknown
      timingProfile: unknown
      enabled: boolean
      criticality: string
    }
    DeviceManualPositionPayload: {
      /** @default Robot1 */
      robotId: string
      /**
       * Format: double
       * @default 0
       */
      targetX: number | string
      /**
       * Format: double
       * @default 0
       */
      targetY: number | string
      /**
       * Format: double
       * @default 0
       */
      targetZ: number | string
      /**
       * Format: double
       * @default 0
       */
      targetR: number | string
      /**
       * Format: double
       * @default 20
       */
      speedPercent: number | string
    }
    DeviceParkPayload: {
      /** @default Robot1 */
      robotId: string
      /**
       * Format: double
       * @default 850
       */
      safeHeightZ: number | string
    }
    DeviceProfilesResponse: {
      templates: components['schemas']['DeviceProfileTemplate'][]
    }
    DeviceProfileTemplate: {
      profileId: string
      deviceType: string
      protocol: string
      defaultConnectionJson: string
      defaultBindingJson: string
      defaultTimingJson: null | string
    }
    DeviceSetSuctionPayload: {
      /** @default Robot1 */
      robotId: string
      /**
       * Format: int32
       * @default 1
       */
      suctionCups: number | string
      /** @default Vacuum */
      action: string
    }
    DeviceStartJogPayload: {
      /** @default Robot1 */
      robotId: string
      /** @default X1 */
      axis: string
      /** @default Positive */
      direction: string
      /** @default false */
      isStepJog: boolean
      /**
       * Format: double
       * @default 0
       */
      stepDistanceMm: number | string
      /**
       * Format: double
       * @default 10
       */
      speedPercent: number | string
    }
    DeviceStopJogPayload: {
      robotId?: null | string
      axis?: null | string
    }
    DeviceSuctionCupStatus: {
      /** Format: int32 */
      cupIndex: number | string
      suctionActive: boolean
      breakActive: boolean
      vacuumOk: boolean
    }
    DeviceTelemetryResponse: {
      deviceId: string
      robotId: string
      /** Format: double */
      actualX: number | string
      /** Format: double */
      actualY: number | string
      /** Format: double */
      actualZ: number | string
      /** Format: double */
      actualR: number | string
      /** Format: double */
      targetX: number | string
      /** Format: double */
      targetY: number | string
      /** Format: double */
      targetZ: number | string
      /** Format: double */
      targetR: number | string
      emergencyStop: boolean
      safetyDoorInterlock: boolean
      servoEnabled: boolean
      flowReset: boolean
      materialPresent: boolean
      inMotion: boolean
      inPosition: boolean
      error: boolean
      /** Format: int32 */
      errorCode: number | string
      suctionCups: components['schemas']['DeviceSuctionCupStatus'][]
      /** Format: date-time */
      sampledAtUtc: string
    }
    DeviceWriteAuditItem: {
      auditId: string
      deviceId: string
      operationKind: string
      logicalKey: string
      valueSummary: string
      resultTransportStatus: string
      protocolStatus: null | string
      /** Format: date-time */
      requestedAtUtc: string
      /** Format: int64 */
      durationMs: number | string
    }
    DictDataDeletePayload: {
      /** Format: uuid */
      id: string
      typeCode: string
      /** Format: uuid */
      typeInstanceId: string
      value?: null | string
    }
    DictDataResponse: {
      /** Format: uuid */
      id: string
      typeCode: string
      /** Format: uuid */
      typeInstanceId: string
      label: string
      value: string
      isEnabled: boolean
      isSystem: boolean
      isCore: boolean
      /** Format: int32 */
      orderNo: number | string
      remark: null | string
      /** Format: int64 */
      version: number | string
      updatedBy: null | string
      /** Format: date-time */
      updatedAt: string
    }
    DictDataSavePayload: {
      /** Format: uuid */
      id: null | string
      typeCode: string
      /** Format: uuid */
      typeInstanceId: string
      label: string
      value: string
      isEnabled: boolean
      /** Format: int32 */
      orderNo: number | string
      remark: null | string
      cssClass?: null | string
      listClass?: null | string
    }
    DictSnapshotResponse: {
      typeCode: string
      /** Format: uuid */
      typeInstanceId: string
      /** Format: int64 */
      typeVersion: number | string
      items: components['schemas']['DictDataResponse'][]
    }
    DictTypeDeletePayload: {
      code: string
      /** Format: uuid */
      typeInstanceId: string
    }
    DictTypeResponse: {
      code: string
      name: string
      isSystem: boolean
      isClosed: boolean
      /** Format: int32 */
      orderNo: number | string
      remark: null | string
      /** Format: uuid */
      typeInstanceId: string
      /** Format: int64 */
      version: number | string
      updatedBy: null | string
      /** Format: date-time */
      updatedAt: string
    }
    DictTypeSavePayload: {
      code: string
      name: string
      isClosed: boolean
      /** Format: int32 */
      orderNo: number | string
      remark: null | string
      /** Format: uuid */
      typeInstanceId?: null | string
    }
    DictTypesResponse: {
      items: components['schemas']['DictTypeResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    /** @enum {unknown} */
    DimensionPolicy: 'NormalizedHorizontalSides' | 'AxisLocked'
    ExpandedBoxPlacementResponse: {
      /** Format: int32 */
      globalSequence: number | string
      /** Format: int32 */
      layerNumber: number | string
      patternKey: string
      /** Format: uuid */
      placementId: string
      /** Format: int32 */
      layerSequence: number | string
      /** Format: double */
      xMm: number | string
      /** Format: double */
      yMm: number | string
      /** Format: double */
      zMm: number | string
      rotation: components['schemas']['BoxRotation']
      labelFace: string
    }
    ExpandedPalletLayoutResponse: {
      /** Format: double */
      nominalPalletLengthMm: number | string
      /** Format: double */
      nominalPalletWidthMm: number | string
      /** Format: int32 */
      layerCount: number | string
      /** Format: int32 */
      totalBoxes: number | string
      /** Format: double */
      totalHeightMm: number | string
      placements: components['schemas']['ExpandedBoxPlacementResponse'][]
    }
    /** @enum {unknown} */
    FreshnessState: 'Unknown' | 'Fresh' | 'Aging' | 'Stale'
    HttpValidationProblemDetails: {
      type?: null | string
      title?: null | string
      /** Format: int32 */
      status?: null | number | string
      detail?: null | string
      instance?: null | string
      errors?: {
        [key: string]: string[]
      }
    }
    InFlightLabelsResponse: {
      items: components['schemas']['InFlightLabelSummary'][]
      /** Format: int32 */
      totalCount: number | string
      /** Format: int32 */
      pendingCount: number | string
      /** @default false */
      mesConnected: boolean
    }
    InFlightLabelSummary: {
      barcode: string
      materialCode: null | string
      materialName: null | string
      /** Format: double */
      grossWeightKg: null | number | string
      /** Format: double */
      netWeightKg: null | number | string
      /** Format: double */
      weightKg: null | number | string
      stage: components['schemas']['BoxFlowStage']
      materialBindingStatus: string
      route: null | components['schemas']['PalletRoute']
      /** Format: date-time */
      identifiedAt: string
      /** Format: date-time */
      updatedAt: string
    }
    JsonElement: unknown
    LabelBindMaterialPayload: {
      barcode: string
      /** Format: uuid */
      recipeVersionId: string
    }
    LayerPatternResponse: {
      key: string
      placements: components['schemas']['BoxPlacementResponse'][]
    }
    /** @enum {unknown} */
    LayerRuleKind: 'SinglePatternRepeat' | 'Alternating' | null
    LayerRuleResponse: {
      kind: components['schemas']['LayerRuleKind']
      primaryPatternKey: string
      alternatePatternKey: null | string
      /** Format: int32 */
      layerCount: number | string
    }
    LoginRequest: {
      userName: string
      password: string
      /** @default false */
      rememberMe: boolean
    }
    LoginResponse: {
      userId: string
      userName: string
      displayName: string
      requiresPasswordChange: boolean
      /** Format: date-time */
      sessionExpiresAt: null | string
    }
    MaterialDeletePayload: {
      /** Format: uuid */
      materialId: string
    }
    MaterialDetailResponse: {
      material: components['schemas']['MaterialResponse']
      /** Format: int32 */
      recipeUsageCount: number | string
      recentRecipeUsages: components['schemas']['MaterialRecipeUsageResponse'][]
      /** Format: int32 */
      productionBatchCount: number | string
      /** Format: int32 */
      palletCycleCount: number | string
    }
    MaterialDimensionsResponse: {
      /** Format: double */
      length: number | string
      /** Format: double */
      width: number | string
      /** Format: double */
      height: number | string
    }
    /** @enum {unknown} */
    MaterialKind: 'FinishedGoods' | 'Packaging'
    MaterialPageResponse: {
      items: components['schemas']['MaterialResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    MaterialPalletizingEligibilityResponse: {
      eligible: boolean
      code: null | string
      disabledReason: null | string
      /** Format: uuid */
      capabilityProfileId: null | string
      /** Format: int64 */
      capabilityRevision: null | number | string
      /** Format: int64 */
      capabilityVersion: null | number | string
    }
    MaterialRecipeUsagePageResponse: {
      items: components['schemas']['MaterialRecipeUsageResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    MaterialRecipeUsageResponse: {
      /** Format: uuid */
      recipeVersionId: string
      /** Format: uuid */
      recipeId: string
      recipeCode: string
      recipeName: string
      /** Format: int64 */
      revision: number | string
      lifecycle: string
      /** Format: int64 */
      version: number | string
    }
    MaterialResponse: {
      /** Format: uuid */
      id: string
      /** Format: int64 */
      version: number | string
      code: string
      name: string
      kind: components['schemas']['MaterialKind']
      status: components['schemas']['MaterialStatus']
      dimensionsMm: null | components['schemas']['MaterialDimensionsResponse']
      unitOfMeasure: string
      barcode: null | string
      gtin: null | string
      /** Format: double */
      tareWeightKg: null | number | string
      enabledForPalletizing: boolean
      palletizingEligibility: components['schemas']['MaterialPalletizingEligibilityResponse']
      notes: null | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      spec?: null | string
      /** Format: double */
      lengthMm?: null | number | string
      /** Format: double */
      widthMm?: null | number | string
      /** Format: double */
      heightMm?: null | number | string
      labelFace?: null | string
    }
    MaterialRevisionSnapshotResponse: {
      /** Format: uuid */
      materialId: string
      /** Format: int64 */
      version: number | string
      code: string
      name: string
      kind: string
      status: string
    }
    MaterialSavePayload: {
      /** Format: uuid */
      materialId: null | string
      code: string
      name: string
      /** @enum {unknown} */
      kind: 'FinishedGoods' | 'Packaging'
      /** @enum {unknown} */
      status: 'Active' | 'Inactive' | 'NeedsMapping'
      /** Format: double */
      lengthMm: null | number | string
      /** Format: double */
      widthMm: null | number | string
      /** Format: double */
      heightMm: null | number | string
      unitOfMeasure: string
      barcode: null | string
      gtin: null | string
      /** Format: double */
      tareWeightKg: null | number | string
      enabledForPalletizing: boolean
      notes: null | string
      spec?: null | string
      labelFace?: null | string
    }
    /** @enum {unknown} */
    MaterialStatus: 'Active' | 'Inactive' | 'NeedsMapping'
    ObservabilityDatabaseResponse: {
      schemaVersion: string
      writable: boolean
      disabledReason: null | string
    }
    ObservabilityResponse: {
      serverEpoch: string
      /** Format: int64 */
      snapshotVersion: number | string
      /** Format: int64 */
      lastStreamSeq: number | string
      /** Format: date-time */
      generatedAt: string
      operatingMode: components['schemas']['OperatingMode']
      runtimeState: components['schemas']['RuntimeState']
      serviceReady: boolean
      operationalReady: boolean
      disabledReasons: string[]
      dpsDatabase: components['schemas']['ObservabilityDatabaseResponse']
      identityDatabase: components['schemas']['ObservabilityDatabaseResponse']
      realtimeDelivery: components['schemas']['RealtimeDeliveryResponse']
      process: components['schemas']['ProcessResourceResponse']
    }
    /** @enum {unknown} */
    OperatingMode: 'Unknown' | 'Manual' | 'Automatic'
    PackagingMaterialRevisionSnapshotResponse: {
      /** Format: uuid */
      materialId: string
      /** Format: int64 */
      version: number | string
      code: string
      name: string
      kind: string
      status: string
      /** Format: double */
      lengthMm: number | string
      /** Format: double */
      widthMm: number | string
      /** Format: double */
      heightMm: number | string
      enabledForPalletizing: boolean
      labelFace?: null | string
    }
    PalletConfirmClearedPayload: {
      palletStationId: string
      physicalPalletAbsentConfirmed: boolean
      plcResult: string
    }
    PalletCycleResponse: {
      /** Format: uuid */
      palletCycleId: string
      palletStationId: string
      /** Format: uuid */
      batchId: null | string
      /** Format: uuid */
      recipeVersionId: string
      recipe: components['schemas']['RecipeProductionSnapshotResponse']
      status: components['schemas']['PalletCycleStatus']
      /** Format: int32 */
      totalPlacedCount: number | string
      /** Format: int32 */
      currentLayer: number | string
      /** Format: int32 */
      currentLayerCount: number | string
      placements: components['schemas']['PalletPlacementResponse'][]
      startedBy: string
      clearReason: null | string
      clearedBy: null | string
      clearDeviceResult: null | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      startedAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      endedAt: null | string
      /** Format: date-time */
      clearedAt: null | string
    }
    /** @enum {unknown} */
    PalletCycleStatus: 'Active' | 'Clearing' | 'Completed' | 'ForceEnded' | 'Terminated'
    PalletDeletePayload: {
      /** Format: uuid */
      palletId: string
    }
    PalletDimensionsResponse: {
      /** Format: double */
      length: number | string
      /** Format: double */
      width: number | string
      /** Format: double */
      height: number | string
    }
    PalletPageResponse: {
      items: components['schemas']['PalletResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    PalletPlacementResponse: {
      /** Format: int32 */
      globalSequence: number | string
      /** Format: int32 */
      layerNumber: number | string
      /** Format: uuid */
      placementId: string
      /** Format: date-time */
      committedAt: string
    }
    PalletPositionSnapshotResponse: {
      /** Format: int32 */
      globalSequence: number | string
      /** Format: int32 */
      layerNumber: number | string
      /** Format: uuid */
      placementId: string
      /** Format: int32 */
      layerSequence: number | string
      /** Format: double */
      xMm: number | string
      /** Format: double */
      yMm: number | string
      /** Format: double */
      zMm: number | string
      rotation: components['schemas']['BoxRotation']
      labelFace: string
    }
    PalletRequestClearPayload: {
      palletStationId: string
    }
    PalletResponse: {
      /** Format: uuid */
      id: string
      /** Format: int64 */
      version: number | string
      code: string
      name: string
      area: string
      status: components['schemas']['PalletStatus']
      dimensionsMm: null | components['schemas']['PalletDimensionsResponse']
      /** Format: double */
      lengthMm: null | number | string
      /** Format: double */
      widthMm: null | number | string
      /** Format: double */
      heightMm: null | number | string
      /** Format: double */
      maxLoadKg: null | number | string
      notes: null | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
    }
    /** @enum {unknown} */
    PalletRoute: 'Upper' | 'Lower' | 'Manual' | null
    PalletSavePayload: {
      /** Format: uuid */
      palletId: null | string
      code: string
      name: string
      area: string
      /** @enum {unknown} */
      status: 'Active' | 'Inactive'
      /** Format: double */
      lengthMm: null | number | string
      /** Format: double */
      widthMm: null | number | string
      /** Format: double */
      heightMm: null | number | string
      /** Format: double */
      maxLoadKg: null | number | string
      notes: null | string
    }
    PalletSpecificationSnapshotResponse: {
      version: string
      /** Format: double */
      usableLengthMm: number | string
      /** Format: double */
      usableWidthMm: number | string
      /** Format: double */
      maximumHeightMm: number | string
      /** Format: double */
      maximumLoadKg: number | string
    }
    PalletStartCyclePayload: {
      palletStationId: string
      /** Format: uuid */
      recipeVersionId: string
      /** Format: uuid */
      batchId: null | string
    }
    PalletStationCalibrationResponse: {
      stationId: string
      area: string
      /** Format: int32 */
      stationIndex: number | string
      /** Format: double */
      originX: number | string
      /** Format: double */
      originY: number | string
      /** Format: double */
      originZ: number | string
      /** Format: double */
      originR: number | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      updatedAt: string
      updatedBy: null | string
      notes: null | string
    }
    PalletStationPageResponse: {
      items: components['schemas']['PalletStationResponse'][]
    }
    PalletStationResponse: {
      palletStationId: string
      state: components['schemas']['PalletStationState']
      /** Format: int64 */
      stateVersion: number | string
      currentCycle: null | components['schemas']['PalletCycleResponse']
      blockedReason: null | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
    }
    /** @enum {unknown} */
    PalletStationState: 'Empty' | 'Active' | 'Full' | 'Clearing' | 'Reconciling' | 'Blocked'
    /** @enum {unknown} */
    PalletStatus: 'Active' | 'Inactive'
    PickPointCalibrationResponse: {
      area: string
      /** Format: double */
      pickX: number | string
      /** Format: double */
      pickY: number | string
      /** Format: double */
      pickZ: number | string
      /** Format: double */
      pickR: number | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      updatedAt: string
      updatedBy: null | string
      notes: null | string
    }
    ProblemDetails: {
      type?: null | string
      title?: null | string
      /** Format: int32 */
      status?: null | number | string
      detail?: null | string
      instance?: null | string
    }
    ProcessResourceResponse: {
      /** Format: date-time */
      startedAt: string
      uptime: string
      /** Format: int64 */
      workingSetBytes: number | string
      /** Format: int64 */
      managedHeapBytes: number | string
      /** Format: int32 */
      threadCount: number | string
    }
    ProductionEligibilityResponse: {
      status: components['schemas']['ProductionEligibilityStatus']
      reasonCodes: string[]
    }
    /** @enum {unknown} */
    ProductionEligibilityStatus: 'Eligible' | 'Ineligible' | 'NotEvaluated'
    RealtimeDeliveryResponse: {
      ready: boolean
      /** Format: date-time */
      lastSuccessfulCycleAt: null | string
      /** Format: date-time */
      lastAttemptAt: null | string
      /** Format: int32 */
      consecutiveFailures: number | string
      /** Format: int32 */
      lastBatchSize: number | string
      lastBatchSaturated: boolean
      disabledReason: null | string
    }
    ReauthenticateRequest: {
      password: string
    }
    ReauthenticateResponse: {
      /** Format: date-time */
      validUntil: string
    }
    RecipeConstraintSnapshotResponse: {
      gripperAndLabelRulesVersion: null | string
      allowedLabelFaces: string[]
      /** Format: double */
      minimumSupportRatio: null | number | string
      /** Format: double */
      maximumCenterOfMassOffsetMm: null | number | string
      palletSpecification: null | components['schemas']['PalletSpecificationSnapshotResponse']
      /** Format: double */
      minimumBoxGapMm?: null | number | string
    }
    RecipeCreateRevisionPayload: {
      /** Format: uuid */
      sourceRecipeVersionId: string
    }
    RecipeDependencySnapshotResponse: {
      finishedMaterial: components['schemas']['MaterialRevisionSnapshotResponse']
      packagingMaterial: components['schemas']['PackagingMaterialRevisionSnapshotResponse']
      operationalCapability: components['schemas']['CapabilityRevisionSnapshotResponse']
    }
    /** @enum {unknown} */
    RecipeLifecycle: 'Draft' | 'ReviewReady' | 'Approved' | 'Published' | 'NeedsRevalidation' | 'Disabled'
    RecipeProductionSnapshotResponse: {
      /** Format: uuid */
      recipeVersionId: string
      /** Format: uuid */
      recipeId: string
      /** Format: int64 */
      recipeRevision: number | string
      /** Format: int64 */
      recipeVersion: number | string
      recipeCode: string
      recipeName: string
      /** Format: uuid */
      finishedMaterialId: string
      /** Format: int64 */
      finishedMaterialVersion: number | string
      finishedMaterialCode: string
      /** Format: uuid */
      packagingMaterialId: string
      /** Format: int64 */
      packagingMaterialVersion: number | string
      packagingMaterialCode: string
      /** Format: int32 */
      layerCount: number | string
      /** Format: int32 */
      totalBoxes: number | string
      /** Format: double */
      nominalPackedUnitWeightKg: null | number | string
      contentHash: string
      ruleSetVersion: string
      positions: components['schemas']['PalletPositionSnapshotResponse'][]
    }
    RecipePublicationResponse: {
      ruleSetVersion: string
      dependencies: components['schemas']['RecipeDependencySnapshotResponse']
      constraints: components['schemas']['RecipeConstraintSnapshotResponse']
      layout: components['schemas']['ExpandedPalletLayoutResponse']
      issues: components['schemas']['RecipeValidationIssueResponse'][]
      productionEligibility: components['schemas']['ProductionEligibilityResponse']
      contentHash: string
    }
    RecipePublishPayload: {
      /** Format: uuid */
      recipeVersionId: string
    }
    RecipeSaveDraftPayload: {
      /** Format: uuid */
      recipeVersionId: null | string
      /** Format: uuid */
      recipeId: null | string
      /** @enum {unknown} */
      lifecycle: 'Draft' | 'ReviewReady' | 'Approved' | 'Published' | 'NeedsRevalidation' | 'Disabled'
      code: string
      name: string
      /** Format: uuid */
      finishedMaterialId: string
      /** Format: uuid */
      packagingMaterialId: string
      /** Format: double */
      nominalPackedUnitWeightKg: null | number | string
      patterns: {
        key: string
        placements: {
          /** Format: uuid */
          placementId: string
          /** Format: int32 */
          sequence: number | string
          /** Format: double */
          xMm: number | string
          /** Format: double */
          yMm: number | string
          /** @enum {unknown} */
          rotation: 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
          labelFace: string
        }[]
      }[]
      layerRule: {
        /** @enum {unknown} */
        kind: 'SinglePatternRepeat' | 'Alternating'
        primaryPatternKey: string
        alternatePatternKey: null | string
        /** Format: int32 */
        layerCount: number | string
      }
    }
    RecipeValidationIssueResponse: {
      code: string
      severity: components['schemas']['RecipeValidationSeverity']
      path: string
      message: string
    }
    /** @enum {unknown} */
    RecipeValidationSeverity: 'Blocking' | 'Warning' | 'NotEvaluated'
    RecipeVersionPageResponse: {
      items: components['schemas']['RecipeVersionSummaryResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    RecipeVersionResponse: {
      /** Format: uuid */
      id: string
      /** Format: uuid */
      recipeId: string
      /** Format: int64 */
      revision: number | string
      /** Format: int64 */
      version: number | string
      code: string
      name: string
      lifecycle: components['schemas']['RecipeLifecycle']
      /** Format: uuid */
      finishedMaterialId: string
      /** Format: uuid */
      packagingMaterialId: string
      /** Format: double */
      nominalPackedUnitWeightKg: null | number | string
      patterns: components['schemas']['LayerPatternResponse'][]
      layerRule: components['schemas']['LayerRuleResponse']
      publication: null | components['schemas']['RecipePublicationResponse']
      currentEvaluation: null | components['schemas']['RecipePublicationResponse']
      createdBy: string
      publishedBy: null | string
      publishReason: null | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      publishedAt: null | string
    }
    RecipeVersionSummaryResponse: {
      /** Format: uuid */
      id: string
      /** Format: uuid */
      recipeId: string
      /** Format: int64 */
      revision: number | string
      /** Format: int64 */
      version: number | string
      code: string
      name: string
      lifecycle: components['schemas']['RecipeLifecycle']
      finishedMaterialCode: string
      packagingMaterialCode: string
      /** Format: int32 */
      layerCount: number | string
      /** Format: int32 */
      boxesPerLayer: number | string
      /** Format: int32 */
      totalBoxes: number | string
      /** Format: double */
      nominalPackedUnitWeightKg: null | number | string
      productionEligibility: components['schemas']['ProductionEligibilityResponse']
      contentHash: null | string
      /** Format: date-time */
      updatedAt: string
    }
    RecoveryCasePageResponse: {
      items: components['schemas']['RecoveryCaseResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    RecoveryCaseResponse: {
      /** Format: uuid */
      caseId: string
      targetKind: components['schemas']['RecoveryTargetKind']
      targetId: string
      barcode: null | string
      reason: components['schemas']['RecoveryReason']
      reasonDetail: string
      status: components['schemas']['RecoveryCaseStatus']
      verdict: null | components['schemas']['RecoveryVerdict']
      resolvedBy: null | string
      resolutionReason: null | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      resolvedAt: null | string
    }
    /** @enum {unknown} */
    RecoveryCaseStatus: 'Open' | 'Resolved' | 'Cancelled'
    /** @enum {unknown} */
    RecoveryReason: 'RobotTaskUnknown' | 'HeldByRobotStalled' | 'BoxFlowBlocked'
    /** @enum {unknown} */
    RecoveryTargetKind: 'PickTask' | 'PlaceTask' | 'BoxFlow'
    /** @enum {unknown} */
    RecoveryVerdict: 'ConfirmedStillAtPickStation' | 'ConfirmedHeldByRobot' | 'ConfirmedPlaced' | null
    /** @enum {unknown} */
    RobotTaskStatus: 'Planned' | 'Submitted' | 'Executing' | 'Done' | 'Failed' | 'Unknown'
    RoleCreatePayload: {
      roleName: string
      displayName: string
    }
    RoleSavePermissionsPayload: {
      roleName: string
      permissions: string[]
    }
    RuntimeSnapshotResponse: {
      serverEpoch: string
      /** Format: int64 */
      snapshotVersion: number | string
      /** Format: int64 */
      lastStreamSeq: number | string
      /** Format: date-time */
      generatedAt: string
      operatingMode: components['schemas']['OperatingMode']
      runtimeState: components['schemas']['RuntimeState']
      serviceReady: boolean
      operationalReady: boolean
      operationalDisabledReasons: string[]
      devices: components['schemas']['DeviceHealthResponse'][]
      /** Format: int32 */
      activeCommandCount: number | string
      activeCommandsTruncated: boolean
      activeCommands: components['schemas']['CommandProjectionResponse'][]
      activeAlarms: components['schemas']['AlarmProjectionResponse'][]
    }
    /** @enum {unknown} */
    RuntimeState:
      'Unknown' | 'Initializing' | 'Ready' | 'Paused' | 'Recovery' | 'Faulted' | 'Maintenance' | 'Stopping'
    SchemaVersionsResponse: {
      dps: string
      identity: string
    }
    SystemConfigDeletePayload: {
      code: string
    }
    SystemConfigResponse: {
      code: string
      name: string
      value: null | string
      groupCode: null | string
      isSystem: boolean
      /** Format: int32 */
      orderNo: number | string
      remark: null | string
      /** Format: int64 */
      version: number | string
      updatedBy: null | string
      /** Format: date-time */
      updatedAt: string
    }
    SystemConfigSavePayload: {
      code: string
      name: string
      value: string
      groupCode: null | string
      /** Format: int32 */
      orderNo: number | string
      remark: null | string
    }
    SystemConfigsResponse: {
      items: components['schemas']['SystemConfigResponse'][]
      /** Format: int32 */
      page: number | string
      /** Format: int32 */
      pageSize: number | string
      /** Format: int32 */
      total: number | string
    }
    SystemRoleResponse: {
      /** Format: uuid */
      roleId: string
      name: string
      displayName: string
      isSystemRole: boolean
      permissions: string[]
      /** Format: int32 */
      userCount: number | string
      /** Format: int64 */
      rowVersion: number | string
    }
    SystemRolesResponse: {
      items: components['schemas']['SystemRoleResponse'][]
      permissionCatalog: string[]
    }
    SystemUserResponse: {
      /** Format: uuid */
      userId: string
      userName: string
      displayName: string
      roles: string[]
      isDisabled: boolean
      requiresPasswordChange: boolean
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      lastLoginAt: null | string
      /** Format: int64 */
      version: number | string
    }
    SystemUsersResponse: {
      items: components['schemas']['SystemUserResponse'][]
    }
    TraceDetailResponse: {
      flow: components['schemas']['BoxFlowResponse']
      pickTasks: components['schemas']['TracePickTaskResponse'][]
      placeTasks: components['schemas']['TracePlaceTaskResponse'][]
    }
    TracePickTaskResponse: {
      /** Format: uuid */
      taskId: string
      barcode: string
      area: components['schemas']['PalletRoute']
      robotId: string
      /** Format: int64 */
      pickReqSeq: number | string
      /** Format: int64 */
      taskSeq: null | number | string
      status: components['schemas']['RobotTaskStatus']
      failureDetail: null | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      finishedAt: null | string
    }
    TracePlaceTaskResponse: {
      /** Format: uuid */
      taskId: string
      barcode: string
      area: components['schemas']['PalletRoute']
      robotId: string
      palletStationId: string
      /** Format: int32 */
      globalSequence: number | string
      /** Format: int32 */
      layerNumber: number | string
      /** Format: uuid */
      placementId: string
      /** Format: int64 */
      taskSeq: null | number | string
      status: components['schemas']['RobotTaskStatus']
      failureDetail: null | string
      /** Format: int64 */
      version: number | string
      /** Format: date-time */
      createdAt: string
      /** Format: date-time */
      updatedAt: string
      /** Format: date-time */
      finishedAt: null | string
    }
    UnlockWorkstationRequest: {
      password: string
    }
    UserAssignRolesPayload: {
      /** Format: uuid */
      userId: string
      roleNames: string[]
    }
    UserCreatePayload: {
      userName: string
      displayName: string
      temporaryPassword: string
      roleNames: string[]
    }
    UserDisablePayload: {
      /** Format: uuid */
      userId: string
    }
    UserResetPasswordPayload: {
      /** Format: uuid */
      userId: string
      temporaryPassword: string
    }
    /** @enum {unknown} */
    WeightVerdict: 'Continue' | 'Ng' | null
  }
  responses: never
  parameters: never
  requestBodies: never
  headers: never
  pathItems: never
}
export type $defs = Record<string, never>
export type operations = Record<string, never>

// 生成方式：fallback 解析器（openapi-typescript 未安装）
// 警告：仅生成结构形状，不包含 JSON Schema 的 format/pattern 等约束。

export type AlarmAcknowledgePayload = {
  alarmId: string
}

export type AlarmProjectionResponse = {
  alarmId: string
  severity: string
  code: string
  message: string
  source: string
  raisedAt: string
  acknowledged: boolean
  version: number | string
  state?: string
  acknowledgedAt?: string | null
  acknowledgedBy?: string | null
  resetAt?: string | null
  resetBy?: string | null
}

export type AlarmResetPayload = {
  alarmId: string
}

export type AntiforgeryTokenResponse = {
  headerName: string
  requestToken: string
}

export type AutoLayoutCandidateResponse = {
  key: string
  boxCount: number | string
  placements: BoxPlacementResponse[]
  displayName?: string | null
  topologyFamily?: string | null
  areaUtilizationRatio?: number | string | null
  centerOfMassOffsetMm?: number | string | null
  diagnostics?: string[] | null
  alternatePlacements?: BoxPlacementResponse[] | null
  interlockingRatio?: number | string | null
  interlockingDescription?: string | null
}

export type AutoLayoutResponse = {
  packagingMaterialId: string
  packagingMaterialVersion: number | string
  candidates: AutoLayoutCandidateResponse[]
}

export type BatchCompletePayload = {
  batchId: string
}

export type BatchCreatePayload = {
  code: string
  recipeVersionId: string
  plannedQuantity: number | string
  source: string
}

export type BatchPageResponse = {
  items: BatchSummaryResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type BatchResponse = {
  batchId: string
  code: string
  recipe: RecipeProductionSnapshotResponse
  plannedQuantity: number | string
  actualQuantity: number | string
  source: string
  status: BatchStatus
  createdBy: string
  startedBy: string | null
  completedBy: string | null
  completionReason: string | null
  version: number | string
  createdAt: string
  updatedAt: string
  startedAt: string | null
  completedAt: string | null
}

export type BatchStartPayload = {
  batchId: string
}

export type BatchStatus = 'Planned' | 'Active' | 'Completed' | 'Cancelled'

export type BatchSummaryResponse = {
  batchId: string
  code: string
  recipe: RecipeProductionSnapshotResponse
  plannedQuantity: number | string
  actualQuantity: number | string
  source: string
  status: BatchStatus
  version: number | string
  createdAt: string
  updatedAt: string
  startedAt: string | null
  completedAt: string | null
}

export type BootstrapResponse = {
  apiContractVersion: string
  realtimeContractVersion: string
  serverReleaseId: string
  hmiReleaseId: string
  schemaVersions: SchemaVersionsResponse
  serverEpoch: string
  runtimeState: string
  serviceReady: boolean
  operationalReady: boolean
  operationalDisabledReasons: string[]
  currentUser: null | CurrentUserResponse
  serverTime: string
}

export type BoxFlowBlockReason =
  | 'WeightEvidenceInvalid'
  | 'WeightPolicyUnconfigured'
  | 'WeightBaselineMissing'
  | 'ScaleResultUnknown'
  | 'CompletionConflict'
  | 'RouteIdentityMismatch'
  | 'RouteReadFailed'
  | 'RoutePolicyUnconfigured'
  | 'RouteDomainUnavailable'
  | 'RouteCompletionConflict'
  | 'PickIdentityMismatch'
  | 'RobotBusy'
  | 'PickFailed'
  | 'PlaceTargetUnavailable'
  | 'PlaceFailed'
  | null

export type BoxFlowPageResponse = {
  items: BoxFlowResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type BoxFlowResponse = {
  barcode: string
  batchId: string | null
  recipeVersionId: string
  recipeCode: string
  stage: BoxFlowStage
  version: number | string
  qrReqSeq: number | string
  qrResultSeq: number | string | null
  scaleReqSeq: number | string | null
  weightResultSeq: number | string | null
  routingReqSeq: number | string | null
  route: null | PalletRoute
  routingPolicyVersion: string | null
  routeResultSeq: number | string | null
  routedAt: string | null
  weightKg: number | string | null
  weightUnit: string | null
  weightQuality: string | null
  weightFreshness: string | null
  weightStable: boolean
  weightObservedAt: string | null
  nominalPackedUnitWeightKg: number | string | null
  deviationKg: number | string | null
  deviationPercent: number | string | null
  verdict: null | WeightVerdict
  judgmentReason: string | null
  policyVersion: string | null
  blockedReason: null | BoxFlowBlockReason
  blockDetail: string | null
  identifiedAt: string
  updatedAt: string
  endedAt: string | null
  grossWeightKg?: number | string | null
  netWeightKg?: number | string | null
  materialBindingStatus?: string
}

export type BoxFlowStage =
  | 'Identified'
  | 'Weighing'
  | 'Judged'
  | 'Weighed'
  | 'RejectedNg'
  | 'Routing'
  | 'RouteCommitted'
  | 'Routed'
  | 'Picking'
  | 'HeldByRobot'
  | 'Placing'
  | 'Placed'
  | 'Blocked'

export type BoxPlacementResponse = {
  placementId: string
  sequence: number | string
  xMm: number | string
  yMm: number | string
  rotation: BoxRotation
  labelFace: string
}

export type BoxRotation = 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'

export type CalibrationSavePayload = {
  targetType: 'Station' | 'PickPoint'
  targetId: string
  x: number | string
  y: number | string
  z: number | string
  r: number | string
  notes?: string | null
}

export type CalibrationSnapshotResponse = {
  stations: PalletStationCalibrationResponse[]
  pickPoints: PickPointCalibrationResponse[]
  timestamp: string
}

export type CapabilityActivatePayload = {
  profileId: string
}

export type CapabilityImpactResponse = {
  affectedPackagingMaterialCount: number | string
  affectedPublishedRecipeCount: number | string
  recipeEligibilityIntegrationAvailable: boolean
  disabledReasons: string[]
}

export type CapabilityLifecycle = 'Draft' | 'Active' | 'Superseded'

export type CapabilityOverviewResponse = {
  activeMechanical: null | CapabilityProfileResponse
  activeOperational: null | CapabilityProfileResponse
  profiles: CapabilityProfileResponse[]
  impact: CapabilityImpactResponse
}

export type CapabilityProfileResponse = {
  id: string
  version: number | string
  scope: CapabilityScope
  revision: number | string
  dimensionPolicy: DimensionPolicy
  lengthMm: CapabilityRangeResponse
  widthMm: CapabilityRangeResponse
  heightMm: CapabilityRangeResponse
  lifecycle: CapabilityLifecycle
  basedOnProfileId: string | null
  basedOnVersion: number | string | null
  reason: string
  createdBy: string
  activatedBy: string | null
  createdAt: string
  updatedAt: string
  activatedAt: string | null
  supersededAt: string | null
}

export type CapabilityRangeResponse = {
  minimum: number | string
  maximum: number | string
}

export type CapabilityRevisionSnapshotResponse = {
  profileId: string
  revision: number | string
  version: number | string
  dimensionPolicy: string
  minLengthMm: number | string
  maxLengthMm: number | string
  minWidthMm: number | string
  maxWidthMm: number | string
  minHeightMm: number | string
  maxHeightMm: number | string
}

export type CapabilitySaveDraftPayload = {
  profileId: string | null
  scope: 'Mechanical' | 'Operational'
  dimensionPolicy: 'NormalizedHorizontalSides' | 'AxisLocked'
  minLengthMm: number | string
  maxLengthMm: number | string
  minWidthMm: number | string
  maxWidthMm: number | string
  minHeightMm: number | string
  maxHeightMm: number | string
}

export type CapabilityScope = 'Mechanical' | 'Operational'

export type ChangePasswordRequest = {
  currentPassword: string
  newPassword: string
}

export type CommandAcceptedResponse = {
  commandId: string
  correlationId: string
  currentState: CommandState
  acceptedAt: string
  version: number | string
  duplicate: boolean
}

export type CommandAuditItemResponse = {
  commandId: string
  commandType: string
  state: CommandState
  actorUserId: string
  reason: string | null
  expectedVersion: number | string | null
  version: number | string
  createdAt: string
  updatedAt: string
  correlationId: string
  failureCode: string | null
}

export type CommandAuditPageResponse = {
  items: CommandAuditItemResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type CommandProjectionResponse = {
  commandId: string
  commandType: string
  state: string
  version: number | string
  updatedAt: string
  correlationId: string
  failureCode: string | null
  failureDetail: string | null
}

export type CommandRequest = {
  commandId: string
  expectedVersion: number | string | null
  reason: string | null
  clientTimestamp: string
  payload: JsonElement
}

export type CommandState =
  | 'Requested'
  | 'Validating'
  | 'Accepted'
  | 'Executing'
  | 'Completed'
  | 'Rejected'
  | 'Failed'
  | 'TimedOut'
  | 'Cancelled'
  | 'Unknown'

export type CommandStatusResponse = {
  commandId: string
  commandType: string
  state: CommandState
  version: number | string
  createdAt: string
  updatedAt: string
  correlationId: string
  failureCode: string | null
  failureDetail: string | null
}

export type ControlLeaseSnapshot = {
  leaseId: string
  target: string
  ownerUserId: string
  status: ControlLeaseStatus
  lastHeartbeatAt: string
  endedAt: string | null
  version: number | string
}

export type ControlLeaseStateResponse = {
  lease: null | ControlLeaseSnapshot
  remoteControlEnabled: boolean
  heartbeatTimeoutSeconds: number | string
  generatedAt: string
}

export type ControlLeaseStatus = 'Held' | 'Released' | 'Expired' | 'TakenOver'

export type CurrentUserResponse = {
  userId: string
  userName: string
  displayName: string
  roles: string[]
  permissions: string[]
  requiresPasswordChange: boolean
  sessionLocked: boolean
  sessionExpiresAt: string | null
  recentReauthenticationUntil: string | null
}

export type DataQuality = 'Unknown' | 'Good' | 'Uncertain' | 'Bad' | 'Stale'

export type DeploymentSettingConstraint = {
  key: string
  value: string
}

export type DeploymentSettingsResponse = {
  transportMode: string
  sessionLifetimeMinutesDefault: number | string
  runtimeQueueCapacity: number | string
  executionQueueCapacity: number | string
  outboxBatchSize: number | string
  outboxPollIntervalMilliseconds: number | string
  communicationDefaultTimeoutMs: number | string
  communicationReconnectMinMs: number | string
  communicationReconnectMaxMs: number | string
  persistenceBusyTimeoutSeconds: number | string
  serverReleaseId: string
  hmiReleaseId: string
  apiContractVersion: string
  realtimeContractVersion: string
  siteConstraints: DeploymentSettingConstraint[]
}

export type DeviceAcknowledgePlcDialogPayload = {
  area?: string
  confirmed?: boolean
  reason?: string | null
}

export type DeviceCalibratePayload = {
  robotId?: string | null
  targetStationId?: string | null
  taughtX?: number | string | null
  taughtY?: number | string | null
  taughtZ?: number | string | null
  taughtR?: number | string | null
  reason?: string | null
}

export type DeviceConnectionProbeRequest = {
  protocol: string
  host: string
  port: number | string
  endpointUrl?: string | null
  timeoutMs?: number | string
}

export type DeviceConnectionProbeResponse = {
  success: boolean
  latencyMs: number | string
  message: string
  details?: string | null
}

export type DeviceDiagnosticsResponse = {
  deviceId: string
  name: string
  deviceType: string
  protocol: string
  activeRevision: number | string | null
  configurationSha256: string | null
  runtimeState: string
  quality: DataQuality
  freshness: FreshnessState
  connected: boolean
  reconnectCount: number | string
  consecutiveFailures: number | string
  lastHeartbeatUtc: string | null
  latencyMs: number | string
  lastError: string | null
  isSuspended: boolean
  latestWriteAudits: DeviceWriteAuditItem[]
}

export type DeviceHealthResponse = {
  deviceId: string
  runtimeState: string
  quality: DataQuality
  freshness: FreshnessState
  sourceTimestamp: string | null
  receivedAt: string | null
  connectionEpoch: number | string
  version: number | string
  disabledReason: string | null
}

export type DeviceHomePayload = {
  robotId?: string
  safeHeightZ?: number | string
}

export type DeviceLedgerActivatePayload = {
  deviceId: string
}

export type DeviceLedgerCriticality = 'Normal' | 'Critical'

export type DeviceLedgerItem = {
  deviceId: string
  name: string
  deviceType: string
  deviceProfile: string
  protocol: string
  connectionProfile: string
  bindingProfile: string
  timingProfile: string
  enabled: boolean
  criticality: DeviceLedgerCriticality
  revision: number | string
  activeRevision: number | string | null
  configurationSha256: string | null
  activationPhase: string
  createdAtUtc: string
  updatedAtUtc: string
}

export type DeviceLedgerPageResponse = {
  items: DeviceLedgerItem[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type DeviceLedgerSavePayload = {
  deviceId: string
  name: string
  deviceType: string
  deviceProfile: string
  protocol: string
  connectionProfile: unknown
  bindingProfile: unknown
  timingProfile: unknown
  enabled: boolean
  criticality: string
}

export type DeviceManualPositionPayload = {
  robotId?: string
  targetX?: number | string
  targetY?: number | string
  targetZ?: number | string
  targetR?: number | string
  speedPercent?: number | string
}

export type DeviceParkPayload = {
  robotId?: string
  safeHeightZ?: number | string
}

export type DeviceProfilesResponse = {
  templates: DeviceProfileTemplate[]
}

export type DeviceProfileTemplate = {
  profileId: string
  deviceType: string
  protocol: string
  defaultConnectionJson: string
  defaultBindingJson: string
  defaultTimingJson: string | null
}

export type DeviceSetSuctionPayload = {
  robotId?: string
  suctionCups?: number | string
  action?: string
}

export type DeviceStartJogPayload = {
  robotId?: string
  axis?: string
  direction?: string
  isStepJog?: boolean
  stepDistanceMm?: number | string
  speedPercent?: number | string
}

export type DeviceStopJogPayload = {
  robotId?: string | null
  axis?: string | null
}

export type DeviceSuctionCupStatus = {
  cupIndex: number | string
  suctionActive: boolean
  breakActive: boolean
  vacuumOk: boolean
}

export type DeviceTelemetryResponse = {
  deviceId: string
  robotId: string
  actualX: number | string
  actualY: number | string
  actualZ: number | string
  actualR: number | string
  targetX: number | string
  targetY: number | string
  targetZ: number | string
  targetR: number | string
  emergencyStop: boolean
  safetyDoorInterlock: boolean
  servoEnabled: boolean
  flowReset: boolean
  materialPresent: boolean
  inMotion: boolean
  inPosition: boolean
  error: boolean
  errorCode: number | string
  suctionCups: DeviceSuctionCupStatus[]
  sampledAtUtc: string
}

export type DeviceWriteAuditItem = {
  auditId: string
  deviceId: string
  operationKind: string
  logicalKey: string
  valueSummary: string
  resultTransportStatus: string
  protocolStatus: string | null
  requestedAtUtc: string
  durationMs: number | string
}

export type DictDataDeletePayload = {
  id: string
  typeCode: string
  typeInstanceId: string
  value?: string | null
}

export type DictDataResponse = {
  id: string
  typeCode: string
  typeInstanceId: string
  label: string
  value: string
  isEnabled: boolean
  isSystem: boolean
  isCore: boolean
  orderNo: number | string
  remark: string | null
  version: number | string
  updatedBy: string | null
  updatedAt: string
}

export type DictDataSavePayload = {
  id: string | null
  typeCode: string
  typeInstanceId: string
  label: string
  value: string
  isEnabled: boolean
  orderNo: number | string
  remark: string | null
  cssClass?: string | null
  listClass?: string | null
}

export type DictSnapshotResponse = {
  typeCode: string
  typeInstanceId: string
  typeVersion: number | string
  items: DictDataResponse[]
}

export type DictTypeDeletePayload = {
  code: string
  typeInstanceId: string
}

export type DictTypeResponse = {
  code: string
  name: string
  isSystem: boolean
  isClosed: boolean
  orderNo: number | string
  remark: string | null
  typeInstanceId: string
  version: number | string
  updatedBy: string | null
  updatedAt: string
}

export type DictTypeSavePayload = {
  code: string
  name: string
  isClosed: boolean
  orderNo: number | string
  remark: string | null
  typeInstanceId?: string | null
}

export type DictTypesResponse = {
  items: DictTypeResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type DimensionPolicy = 'NormalizedHorizontalSides' | 'AxisLocked'

export type ExpandedBoxPlacementResponse = {
  globalSequence: number | string
  layerNumber: number | string
  patternKey: string
  placementId: string
  layerSequence: number | string
  xMm: number | string
  yMm: number | string
  zMm: number | string
  rotation: BoxRotation
  labelFace: string
}

export type ExpandedPalletLayoutResponse = {
  nominalPalletLengthMm: number | string
  nominalPalletWidthMm: number | string
  layerCount: number | string
  totalBoxes: number | string
  totalHeightMm: number | string
  placements: ExpandedBoxPlacementResponse[]
}

export type FreshnessState = 'Unknown' | 'Fresh' | 'Aging' | 'Stale'

export type HttpValidationProblemDetails = {
  type?: string | null
  title?: string | null
  status?: number | string | null
  detail?: string | null
  instance?: string | null
  errors?: Record<string, string[]>
}

export type InFlightLabelsResponse = {
  items: InFlightLabelSummary[]
  totalCount: number | string
  pendingCount: number | string
  mesConnected?: boolean
}

export type InFlightLabelSummary = {
  barcode: string
  materialCode: string | null
  materialName: string | null
  grossWeightKg: number | string | null
  netWeightKg: number | string | null
  weightKg: number | string | null
  stage: BoxFlowStage
  materialBindingStatus: string
  route: null | PalletRoute
  identifiedAt: string
  updatedAt: string
}

export type JsonElement = unknown

export type LabelBindMaterialPayload = {
  barcode: string
  recipeVersionId: string
}

export type LayerPatternResponse = {
  key: string
  placements: BoxPlacementResponse[]
}

export type LayerRuleKind = 'SinglePatternRepeat' | 'Alternating' | null

export type LayerRuleResponse = {
  kind: LayerRuleKind
  primaryPatternKey: string
  alternatePatternKey: string | null
  layerCount: number | string
}

export type LoginRequest = {
  userName: string
  password: string
  rememberMe?: boolean
}

export type LoginResponse = {
  userId: string
  userName: string
  displayName: string
  requiresPasswordChange: boolean
  sessionExpiresAt: string | null
}

export type MaterialDeletePayload = {
  materialId: string
}

export type MaterialDetailResponse = {
  material: MaterialResponse
  recipeUsageCount: number | string
  recentRecipeUsages: MaterialRecipeUsageResponse[]
  productionBatchCount: number | string
  palletCycleCount: number | string
}

export type MaterialDimensionsResponse = {
  length: number | string
  width: number | string
  height: number | string
}

export type MaterialKind = 'FinishedGoods' | 'Packaging'

export type MaterialPageResponse = {
  items: MaterialResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type MaterialPalletizingEligibilityResponse = {
  eligible: boolean
  code: string | null
  disabledReason: string | null
  capabilityProfileId: string | null
  capabilityRevision: number | string | null
  capabilityVersion: number | string | null
}

export type MaterialRecipeUsagePageResponse = {
  items: MaterialRecipeUsageResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type MaterialRecipeUsageResponse = {
  recipeVersionId: string
  recipeId: string
  recipeCode: string
  recipeName: string
  revision: number | string
  lifecycle: string
  version: number | string
}

export type MaterialResponse = {
  id: string
  version: number | string
  code: string
  name: string
  kind: MaterialKind
  status: MaterialStatus
  dimensionsMm: null | MaterialDimensionsResponse
  unitOfMeasure: string
  barcode: string | null
  gtin: string | null
  tareWeightKg: number | string | null
  enabledForPalletizing: boolean
  palletizingEligibility: MaterialPalletizingEligibilityResponse
  notes: string | null
  createdAt: string
  updatedAt: string
  spec?: string | null
  lengthMm?: number | string | null
  widthMm?: number | string | null
  heightMm?: number | string | null
  labelFace?: string | null
}

export type MaterialRevisionSnapshotResponse = {
  materialId: string
  version: number | string
  code: string
  name: string
  kind: string
  status: string
}

export type MaterialSavePayload = {
  materialId: string | null
  code: string
  name: string
  kind: 'FinishedGoods' | 'Packaging'
  status: 'Active' | 'Inactive' | 'NeedsMapping'
  lengthMm: number | string | null
  widthMm: number | string | null
  heightMm: number | string | null
  unitOfMeasure: string
  barcode: string | null
  gtin: string | null
  tareWeightKg: number | string | null
  enabledForPalletizing: boolean
  notes: string | null
  spec?: string | null
  labelFace?: string | null
}

export type MaterialStatus = 'Active' | 'Inactive' | 'NeedsMapping'

export type ObservabilityDatabaseResponse = {
  schemaVersion: string
  writable: boolean
  disabledReason: string | null
}

export type ObservabilityResponse = {
  serverEpoch: string
  snapshotVersion: number | string
  lastStreamSeq: number | string
  generatedAt: string
  operatingMode: OperatingMode
  runtimeState: RuntimeState
  serviceReady: boolean
  operationalReady: boolean
  disabledReasons: string[]
  dpsDatabase: ObservabilityDatabaseResponse
  identityDatabase: ObservabilityDatabaseResponse
  realtimeDelivery: RealtimeDeliveryResponse
  process: ProcessResourceResponse
}

export type OperatingMode = 'Unknown' | 'Manual' | 'Automatic'

export type PackagingMaterialRevisionSnapshotResponse = {
  materialId: string
  version: number | string
  code: string
  name: string
  kind: string
  status: string
  lengthMm: number | string
  widthMm: number | string
  heightMm: number | string
  enabledForPalletizing: boolean
  labelFace?: string | null
}

export type PalletConfirmClearedPayload = {
  palletStationId: string
  physicalPalletAbsentConfirmed: boolean
  plcResult: string
}

export type PalletCycleResponse = {
  palletCycleId: string
  palletStationId: string
  batchId: string | null
  recipeVersionId: string
  recipe: RecipeProductionSnapshotResponse
  status: PalletCycleStatus
  totalPlacedCount: number | string
  currentLayer: number | string
  currentLayerCount: number | string
  placements: PalletPlacementResponse[]
  startedBy: string
  clearReason: string | null
  clearedBy: string | null
  clearDeviceResult: string | null
  version: number | string
  startedAt: string
  updatedAt: string
  endedAt: string | null
  clearedAt: string | null
}

export type PalletCycleStatus = 'Active' | 'Clearing' | 'Completed' | 'ForceEnded' | 'Terminated'

export type PalletDeletePayload = {
  palletId: string
}

export type PalletDimensionsResponse = {
  length: number | string
  width: number | string
  height: number | string
}

export type PalletPageResponse = {
  items: PalletResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type PalletPlacementResponse = {
  globalSequence: number | string
  layerNumber: number | string
  placementId: string
  committedAt: string
}

export type PalletPositionSnapshotResponse = {
  globalSequence: number | string
  layerNumber: number | string
  placementId: string
  layerSequence: number | string
  xMm: number | string
  yMm: number | string
  zMm: number | string
  rotation: BoxRotation
  labelFace: string
}

export type PalletRequestClearPayload = {
  palletStationId: string
}

export type PalletResponse = {
  id: string
  version: number | string
  code: string
  name: string
  area: string
  status: PalletStatus
  dimensionsMm: null | PalletDimensionsResponse
  lengthMm: number | string | null
  widthMm: number | string | null
  heightMm: number | string | null
  maxLoadKg: number | string | null
  notes: string | null
  createdAt: string
  updatedAt: string
}

export type PalletRoute = 'Upper' | 'Lower' | 'Manual' | null

export type PalletSavePayload = {
  palletId: string | null
  code: string
  name: string
  area: string
  status: 'Active' | 'Inactive'
  lengthMm: number | string | null
  widthMm: number | string | null
  heightMm: number | string | null
  maxLoadKg: number | string | null
  notes: string | null
}

export type PalletSpecificationSnapshotResponse = {
  version: string
  usableLengthMm: number | string
  usableWidthMm: number | string
  maximumHeightMm: number | string
  maximumLoadKg: number | string
}

export type PalletStartCyclePayload = {
  palletStationId: string
  recipeVersionId: string
  batchId: string | null
}

export type PalletStationCalibrationResponse = {
  stationId: string
  area: string
  stationIndex: number | string
  originX: number | string
  originY: number | string
  originZ: number | string
  originR: number | string
  version: number | string
  updatedAt: string
  updatedBy: string | null
  notes: string | null
}

export type PalletStationPageResponse = {
  items: PalletStationResponse[]
}

export type PalletStationResponse = {
  palletStationId: string
  state: PalletStationState
  stateVersion: number | string
  currentCycle: null | PalletCycleResponse
  blockedReason: string | null
  createdAt: string
  updatedAt: string
}

export type PalletStationState = 'Empty' | 'Active' | 'Full' | 'Clearing' | 'Reconciling' | 'Blocked'

export type PalletStatus = 'Active' | 'Inactive'

export type PickPointCalibrationResponse = {
  area: string
  pickX: number | string
  pickY: number | string
  pickZ: number | string
  pickR: number | string
  version: number | string
  updatedAt: string
  updatedBy: string | null
  notes: string | null
}

export type ProblemDetails = {
  type?: string | null
  title?: string | null
  status?: number | string | null
  detail?: string | null
  instance?: string | null
}

export type ProcessResourceResponse = {
  startedAt: string
  uptime: string
  workingSetBytes: number | string
  managedHeapBytes: number | string
  threadCount: number | string
}

export type ProductionEligibilityResponse = {
  status: ProductionEligibilityStatus
  reasonCodes: string[]
}

export type ProductionEligibilityStatus = 'Eligible' | 'Ineligible' | 'NotEvaluated'

export type RealtimeDeliveryResponse = {
  ready: boolean
  lastSuccessfulCycleAt: string | null
  lastAttemptAt: string | null
  consecutiveFailures: number | string
  lastBatchSize: number | string
  lastBatchSaturated: boolean
  disabledReason: string | null
}

export type ReauthenticateRequest = {
  password: string
}

export type ReauthenticateResponse = {
  validUntil: string
}

export type RecipeConstraintSnapshotResponse = {
  gripperAndLabelRulesVersion: string | null
  allowedLabelFaces: string[]
  minimumSupportRatio: number | string | null
  maximumCenterOfMassOffsetMm: number | string | null
  palletSpecification: null | PalletSpecificationSnapshotResponse
  minimumBoxGapMm?: number | string | null
}

export type RecipeCreateRevisionPayload = {
  sourceRecipeVersionId: string
}

export type RecipeDependencySnapshotResponse = {
  finishedMaterial: MaterialRevisionSnapshotResponse
  packagingMaterial: PackagingMaterialRevisionSnapshotResponse
  operationalCapability: CapabilityRevisionSnapshotResponse
}

export type RecipeLifecycle =
  'Draft' | 'ReviewReady' | 'Approved' | 'Published' | 'NeedsRevalidation' | 'Disabled'

export type RecipeProductionSnapshotResponse = {
  recipeVersionId: string
  recipeId: string
  recipeRevision: number | string
  recipeVersion: number | string
  recipeCode: string
  recipeName: string
  finishedMaterialId: string
  finishedMaterialVersion: number | string
  finishedMaterialCode: string
  packagingMaterialId: string
  packagingMaterialVersion: number | string
  packagingMaterialCode: string
  layerCount: number | string
  totalBoxes: number | string
  nominalPackedUnitWeightKg: number | string | null
  contentHash: string
  ruleSetVersion: string
  positions: PalletPositionSnapshotResponse[]
}

export type RecipePublicationResponse = {
  ruleSetVersion: string
  dependencies: RecipeDependencySnapshotResponse
  constraints: RecipeConstraintSnapshotResponse
  layout: ExpandedPalletLayoutResponse
  issues: RecipeValidationIssueResponse[]
  productionEligibility: ProductionEligibilityResponse
  contentHash: string
}

export type RecipePublishPayload = {
  recipeVersionId: string
}

export type RecipeSaveDraftPayload = {
  recipeVersionId: string | null
  recipeId: string | null
  lifecycle: 'Draft' | 'ReviewReady' | 'Approved' | 'Published' | 'NeedsRevalidation' | 'Disabled'
  code: string
  name: string
  finishedMaterialId: string
  packagingMaterialId: string
  nominalPackedUnitWeightKg: number | string | null
  patterns: {
    key: string
    placements: {
      placementId: string
      sequence: number | string
      xMm: number | string
      yMm: number | string
      rotation: 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
      labelFace: string
    }[]
  }[]
  layerRule: {
    kind: 'SinglePatternRepeat' | 'Alternating'
    primaryPatternKey: string
    alternatePatternKey: string | null
    layerCount: number | string
  }
}

export type RecipeValidationIssueResponse = {
  code: string
  severity: RecipeValidationSeverity
  path: string
  message: string
}

export type RecipeValidationSeverity = 'Blocking' | 'Warning' | 'NotEvaluated'

export type RecipeVersionPageResponse = {
  items: RecipeVersionSummaryResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type RecipeVersionResponse = {
  id: string
  recipeId: string
  revision: number | string
  version: number | string
  code: string
  name: string
  lifecycle: RecipeLifecycle
  finishedMaterialId: string
  packagingMaterialId: string
  nominalPackedUnitWeightKg: number | string | null
  patterns: LayerPatternResponse[]
  layerRule: LayerRuleResponse
  publication: null | RecipePublicationResponse
  currentEvaluation: null | RecipePublicationResponse
  createdBy: string
  publishedBy: string | null
  publishReason: string | null
  createdAt: string
  updatedAt: string
  publishedAt: string | null
}

export type RecipeVersionSummaryResponse = {
  id: string
  recipeId: string
  revision: number | string
  version: number | string
  code: string
  name: string
  lifecycle: RecipeLifecycle
  finishedMaterialCode: string
  packagingMaterialCode: string
  layerCount: number | string
  boxesPerLayer: number | string
  totalBoxes: number | string
  nominalPackedUnitWeightKg: number | string | null
  productionEligibility: ProductionEligibilityResponse
  contentHash: string | null
  updatedAt: string
}

export type RecoveryCasePageResponse = {
  items: RecoveryCaseResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type RecoveryCaseResponse = {
  caseId: string
  targetKind: RecoveryTargetKind
  targetId: string
  barcode: string | null
  reason: RecoveryReason
  reasonDetail: string
  status: RecoveryCaseStatus
  verdict: null | RecoveryVerdict
  resolvedBy: string | null
  resolutionReason: string | null
  version: number | string
  createdAt: string
  updatedAt: string
  resolvedAt: string | null
}

export type RecoveryCaseStatus = 'Open' | 'Resolved' | 'Cancelled'

export type RecoveryReason = 'RobotTaskUnknown' | 'HeldByRobotStalled' | 'BoxFlowBlocked'

export type RecoveryTargetKind = 'PickTask' | 'PlaceTask' | 'BoxFlow'

export type RecoveryVerdict =
  'ConfirmedStillAtPickStation' | 'ConfirmedHeldByRobot' | 'ConfirmedPlaced' | null

export type RobotTaskStatus = 'Planned' | 'Submitted' | 'Executing' | 'Done' | 'Failed' | 'Unknown'

export type RoleCreatePayload = {
  roleName: string
  displayName: string
}

export type RoleSavePermissionsPayload = {
  roleName: string
  permissions: string[]
}

export type RuntimeSnapshotResponse = {
  serverEpoch: string
  snapshotVersion: number | string
  lastStreamSeq: number | string
  generatedAt: string
  operatingMode: OperatingMode
  runtimeState: RuntimeState
  serviceReady: boolean
  operationalReady: boolean
  operationalDisabledReasons: string[]
  devices: DeviceHealthResponse[]
  activeCommandCount: number | string
  activeCommandsTruncated: boolean
  activeCommands: CommandProjectionResponse[]
  activeAlarms: AlarmProjectionResponse[]
}

export type RuntimeState =
  'Unknown' | 'Initializing' | 'Ready' | 'Paused' | 'Recovery' | 'Faulted' | 'Maintenance' | 'Stopping'

export type SchemaVersionsResponse = {
  dps: string
  identity: string
}

export type SystemConfigDeletePayload = {
  code: string
}

export type SystemConfigResponse = {
  code: string
  name: string
  value: string | null
  groupCode: string | null
  isSystem: boolean
  orderNo: number | string
  remark: string | null
  version: number | string
  updatedBy: string | null
  updatedAt: string
}

export type SystemConfigSavePayload = {
  code: string
  name: string
  value: string
  groupCode: string | null
  orderNo: number | string
  remark: string | null
}

export type SystemConfigsResponse = {
  items: SystemConfigResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type SystemRoleResponse = {
  roleId: string
  name: string
  displayName: string
  isSystemRole: boolean
  permissions: string[]
  userCount: number | string
  rowVersion: number | string
}

export type SystemRolesResponse = {
  items: SystemRoleResponse[]
  permissionCatalog: string[]
}

export type SystemUserResponse = {
  userId: string
  userName: string
  displayName: string
  roles: string[]
  isDisabled: boolean
  requiresPasswordChange: boolean
  createdAt: string
  lastLoginAt: string | null
  version: number | string
}

export type SystemUsersResponse = {
  items: SystemUserResponse[]
}

export type TraceDetailResponse = {
  flow: BoxFlowResponse
  pickTasks: TracePickTaskResponse[]
  placeTasks: TracePlaceTaskResponse[]
}

export type TracePickTaskResponse = {
  taskId: string
  barcode: string
  area: PalletRoute
  robotId: string
  pickReqSeq: number | string
  taskSeq: number | string | null
  status: RobotTaskStatus
  failureDetail: string | null
  version: number | string
  createdAt: string
  updatedAt: string
  finishedAt: string | null
}

export type TracePlaceTaskResponse = {
  taskId: string
  barcode: string
  area: PalletRoute
  robotId: string
  palletStationId: string
  globalSequence: number | string
  layerNumber: number | string
  placementId: string
  taskSeq: number | string | null
  status: RobotTaskStatus
  failureDetail: string | null
  version: number | string
  createdAt: string
  updatedAt: string
  finishedAt: string | null
}

export type UnlockWorkstationRequest = {
  password: string
}

export type UserAssignRolesPayload = {
  userId: string
  roleNames: string[]
}

export type UserCreatePayload = {
  userName: string
  displayName: string
  temporaryPassword: string
  roleNames: string[]
}

export type UserDisablePayload = {
  userId: string
}

export type UserResetPasswordPayload = {
  userId: string
  temporaryPassword: string
}

export type WeightVerdict = 'Continue' | 'Ng' | null
