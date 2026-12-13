using CashFlow.Management.Api.Errors;
using CashFlow.Management.Application.Common;

namespace CashFlow.UnitTests.Management.Api;

public sealed class ResultMapperTests
{
    [Fact]
    public void Erros_sao_agrupados_por_campo_em_validation_problem_400()
    {
        var problem = ResultMapper.ValidationProblem(
        [
            new ValidationError("amount", "O valor é obrigatório."),
            new ValidationError("amount", "O valor deve ser maior que zero."),
            new ValidationError("date", "A data do lançamento é obrigatória."),
        ]);

        problem.StatusCode.Should().Be(400);
        problem.ProblemDetails.Title.Should().Be("Requisição inválida");
        problem.ProblemDetails.Errors.Should().HaveCount(2);
        problem.ProblemDetails.Errors["amount"].Should().HaveCount(2);
        problem.ProblemDetails.Errors["date"].Should().ContainSingle();
    }

    [Fact]
    public void Nao_encontrado_vira_problem_404_com_a_mensagem()
    {
        var problem = ResultMapper.NotFound("Lançamento x não encontrado.");

        problem.StatusCode.Should().Be(404);
        problem.ProblemDetails.Title.Should().Be("Recurso não encontrado");
        problem.ProblemDetails.Detail.Should().Be("Lançamento x não encontrado.");
    }
}
